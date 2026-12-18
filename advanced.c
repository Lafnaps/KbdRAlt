// SPDX-License-Identifier: AGPL-3.0-or-later
#include "kbdralt.h"
#include <ntstrsafe.h>

#define ADV_TAG '3AbK'
#define ADV_MAX_BYTES (1024 * 1024)
#define ADV_MAX_PROFILES 64
C_ASSERT(sizeof(KgRule) == 44);
typedef struct {
    UNICODE_STRING instance;
    KBD_ROWS rows;
} PROFILE;
typedef struct {
    GUID id;
    ULONG count;
    PROFILE profiles[ADV_MAX_PROFILES];
    ULONG payload[1];
} DOCUMENT;
static DOCUMENT *Current;
static GUID ActiveId, ConfirmedId;
static BOOLEAN Bypassed;
static BOOLEAN Trying;
static LONGLONG BootStamp;
static const GUID EmptyId = {0};

static BOOLEAN sameId(const GUID *a, const GUID *b)
{
    return RtlEqualMemory(a, b, sizeof(*a));
}

static NTSTATUS parse(DOCUMENT *d, ULONG length)
{
    const ULONG *words = d->payload;
    if (length < 12 || words[0] != 2 || !words[1] || words[1] > ADV_MAX_PROFILES ||
        !words[2] || words[2] > KG_LAYERS) return STATUS_DATA_ERROR;
    d->count = words[1];
    ULONG layers = words[2];
    const UCHAR *p = (const UCHAR *)(words + 3);
    length -= 12;
    for (ULONG i = 0; i < d->count; ++i) {
        if (length < 8) return STATUS_DATA_ERROR;
        ULONG chars = ((const ULONG *)p)[0], n = ((const ULONG *)p)[1];
        if (chars > 200 || (i == 0) != (chars == 0) || n > layers * KG_KEYS)
            return STATUS_DATA_ERROR;
        ULONG nameBytes = (chars * 2 + 3) & ~3u;
        ULONG block = 8 + nameBytes + n * sizeof(KgRule);
        if (block > length) return STATUS_DATA_ERROR;
        PROFILE *profile = &d->profiles[i];
        profile->instance.Buffer = (PWSTR)(p + 8);
        profile->instance.Length = profile->instance.MaximumLength = (USHORT)(chars * 2);
        for (ULONG ch = 0; ch < chars; ++ch)
            if (profile->instance.Buffer[ch] < 32) return STATUS_DATA_ERROR;
        for (ULONG j = 0; j < i; ++j)
            if (RtlEqualUnicodeString(&profile->instance, &d->profiles[j].instance, TRUE))
                return STATUS_DATA_ERROR;
        const KgRule *rules = (const KgRule *)(p + 8 + nameBytes);
        ULONG previous = 0;
        for (ULONG j = 0; j < n; ++j) {
            ULONG index = rules[j].layer * KG_KEYS + rules[j].input;
            if (!KgValid(&rules[j]) || rules[j].layer >= layers || rules[j].target >= layers ||
                (j && index <= previous)) return STATUS_DATA_ERROR;
            previous = index;
        }
        profile->rows.rules = rules;
        profile->rows.count = n;
        p += block;
        length -= block;
    }
    return length == 0 ? STATUS_SUCCESS : STATUS_DATA_ERROR;
}

static NTSTATUS readDocument(WDFKEY key, const GUID *id, DOCUMENT **result)
{
    UNICODE_STRING guidText, name;
    WCHAR buf[52];
    NTSTATUS status = RtlStringFromGUID(id, &guidText);
    if (!NT_SUCCESS(status)) return status;
    RtlInitEmptyUnicodeString(&name, buf, sizeof(buf));
    RtlAppendUnicodeToString(&name, L"Blob:");
    status = RtlAppendUnicodeStringToString(&name, &guidText);
    RtlFreeUnicodeString(&guidText);
    if (!NT_SUCCESS(status)) return status;
    ULONG size = 0, type = 0;
    status = WdfRegistryQueryValue(key, &name, 0, NULL, &size, &type);
    if (status != STATUS_BUFFER_OVERFLOW && status != STATUS_BUFFER_TOO_SMALL && !NT_SUCCESS(status)) return status;
    if (size < 12 || size > ADV_MAX_BYTES) return STATUS_DATA_ERROR;
    DOCUMENT *d = ExAllocatePool2(POOL_FLAG_NON_PAGED, FIELD_OFFSET(DOCUMENT, payload) + size, ADV_TAG);
    if (!d) return STATUS_INSUFFICIENT_RESOURCES;
    status = WdfRegistryQueryValue(key, &name, size, d->payload, &size, &type);
    if (NT_SUCCESS(status)) status = type == REG_BINARY ? parse(d, size) : STATUS_DATA_ERROR;
    if (!NT_SUCCESS(status)) { ExFreePoolWithTag(d, ADV_TAG); return status; }
    d->id = *id;
    *result = d;
    return STATUS_SUCCESS;
}

static KBD_VIEW view(DOCUMENT *d, PCUNICODE_STRING instance)
{
    KBD_VIEW v = {0};
    if (d) {
        v.enabled = TRUE;
        v.global = d->profiles[0].rows;
        for (ULONG i = 1; i < d->count; ++i) {
            if (RtlEqualUnicodeString(instance, &d->profiles[i].instance, TRUE)) {
                v.local = d->profiles[i].rows;
                break;
            }
        }
    }
    return v;
}

void KbdBindAdvanced(PDEVICE_EXTENSION dev)
{
    KBD_VIEW v = view(Current, &dev->Instance);
    KIRQL irql;
    KeAcquireSpinLock(&KbdConfigLock, &irql);
    dev->View = v;
    KeReleaseSpinLock(&KbdConfigLock, irql);
}

void KbdInitAdvanced(WDFKEY runtime)
{
    DECLARE_CONST_UNICODE_STRING(cap, L":Engine");
    LARGE_INTEGER now;
    KeQuerySystemTimePrecise(&now);
    BootStamp = now.QuadPart;
    LONGLONG values[2] = {2, BootStamp};
    WdfRegistryAssignValue(runtime, &cap, REG_BINARY, sizeof(values), values);
}

static NTSTATUS binary(WDFKEY key, PCUNICODE_STRING name, void *buf, ULONG expected)
{
    ULONG type, length;
    NTSTATUS status = WdfRegistryQueryValue(key, name, expected, buf, &length, &type);
    return NT_SUCCESS(status) && (length != expected || type != REG_BINARY) ? STATUS_DATA_ERROR : status;
}

void KbdRefreshAdvanced(WDFKEY key, WDFKEY runtime, PLIST_ENTRY devices, LONGLONG *expiry)
{
    DECLARE_CONST_UNICODE_STRING(active, L"ActiveGeneration");
    DECLARE_CONST_UNICODE_STRING(trial, L"TrialGeneration");
    DECLARE_CONST_UNICODE_STRING(state, L":Generation");
    GUID ids[2] = {0}, selected = {0};
    struct { LONGLONG boot, end; GUID id; } preview;
    struct { GUID id; ULONG trial, pending; NTSTATUS error; } report = {0};
    LARGE_INTEGER now;
    KeQuerySystemTimePrecise(&now);
    NTSTATUS status = binary(key, &active, ids, sizeof(ids));
    if (status == STATUS_OBJECT_NAME_NOT_FOUND) status = STATUS_SUCCESS;
    if (NT_SUCCESS(status)) selected = ids[0];
    NTSTATUS ts = binary(key, &trial, &preview, sizeof(preview));
    BOOLEAN testing = NT_SUCCESS(ts) && preview.boot == BootStamp && preview.end > now.QuadPart &&
                      preview.end - now.QuadPart <= 150000000 && !sameId(&preview.id, &EmptyId);
    if (testing) {
        selected = preview.id;
        if (!*expiry || *expiry > preview.end) *expiry = preview.end;
    }
    DOCUMENT *next = NULL;
    report.error = status;
    if (NT_SUCCESS(status) && !sameId(&selected, &ActiveId) && !sameId(&selected, &EmptyId)) {
        status = readDocument(key, &selected, &next);
        report.error = status;
    }
    if (!NT_SUCCESS(status) && (Trying || !Current)) {
        // An expired trial must release its table even if its saved descriptor is damaged.
        selected = Trying ? ConfirmedId : (testing ? ids[0] : ids[1]);
        testing = FALSE;
        status = STATUS_SUCCESS;
        if (!sameId(&selected, &ActiveId) && !sameId(&selected, &EmptyId))
            status = readDocument(key, &selected, &next);
        if (!NT_SUCCESS(status) && Trying) { selected = EmptyId; status = STATUS_SUCCESS; }
    }
    if (NT_SUCCESS(status) && !sameId(&selected, &ActiveId)) {
        for (PLIST_ENTRY p = devices->Flink; p != devices; p = p->Flink) {
            PDEVICE_EXTENSION dev = CONTAINING_RECORD(p, DEVICE_EXTENSION, Link);
            dev->PreparedView = view(next, &dev->Instance);
        }
        KIRQL irql;
        KeAcquireSpinLock(&KbdConfigLock, &irql);
        if (!KbdKeysDown) {
            for (PLIST_ENTRY p = devices->Flink; p != devices; p = p->Flink) {
                PDEVICE_EXTENSION dev = CONTAINING_RECORD(p, DEVICE_EXTENSION, Link);
                dev->View = dev->PreparedView;
            }
            DOCUMENT *old = Current;
            Current = next;
            next = old;
            ActiveId = selected;
            Trying = testing;
        } else {
            report.pending = 1;
            KbdConfigPending = TRUE;
        }
        KeReleaseSpinLock(&KbdConfigLock, irql);
    } else if (NT_SUCCESS(status)) Trying = testing;
    if (NT_SUCCESS(status) && !Trying) ConfirmedId = ActiveId;
    // v2 is independent of legacy profile validity. Pausing and resuming must also
    // work when an older editor has left an unreadable v1 table behind.
    DECLARE_CONST_UNICODE_STRING(bypassName, L"Bypass");
    ULONG bypass = 0;
    NTSTATUS bs = WdfRegistryQueryULong(key, &bypassName, &bypass);
    if (bs == STATUS_OBJECT_NAME_NOT_FOUND) bs = STATUS_SUCCESS;
    if (NT_SUCCESS(bs) && bypass <= 1) {
        KIRQL irql;
        KeAcquireSpinLock(&KbdConfigLock, &irql);
        if (!KbdKeysDown) Bypassed = (BOOLEAN)bypass;
        else if (Current && Bypassed != bypass) { report.pending = 1; KbdConfigPending = TRUE; }
        KeReleaseSpinLock(&KbdConfigLock, irql);
    } else if (NT_SUCCESS(report.error)) report.error = STATUS_DATA_ERROR;
    if (next) ExFreePoolWithTag(next, ADV_TAG);
    report.id = ActiveId;
    report.trial = Trying;
    if (runtime) WdfRegistryAssignValue(runtime, &state, REG_BINARY, sizeof(report), &report);
}

void KbdFreeAdvanced(void)
{
    if (Current) ExFreePoolWithTag(Current, ADV_TAG);
    Current = NULL;
}

static const KgRule *find(KBD_ROWS rows, unsigned layer, unsigned input)
{
    unsigned target = layer * KG_KEYS + input, lo = 0, hi = rows.count;
    while (lo < hi) {
        unsigned mid = lo + (hi - lo) / 2;
        const KgRule *r = &rows.rules[mid];
        unsigned index = r->layer * KG_KEYS + r->input;
        if (index == target) return r;
        if (index < target) lo = mid + 1;
        else hi = mid;
    }
    return NULL;
}

void KbdLookup(void *context, unsigned layer, unsigned input, KgRule *out)
{
    PDEVICE_EXTENSION d = context;
    RtlZeroMemory(out, sizeof(*out));
    out->input = (USHORT)input;
    out->mode = KgNative;
    if (d->View.enabled) {
        if (Bypassed) return;
        const KgRule *r = find(d->View.local, layer, input);
        if (!r) r = find(d->View.global, layer, input);
        if (!r && layer) r = find(d->View.local, 0, input);
        if (!r && layer) r = find(d->View.global, 0, input);
        if (r) *out = *r;
        return;
    }
    if ((d->ActiveSource & 7) == 3) return;
    for (ULONG i = 0; i < d->Active.Count; ++i) {
        const KBDRALT_RULE *r = &d->Active.Rule[i];
        if (r->InScan + 256u * r->InExtended != input) continue;
        out->mode = (UCHAR)r->Mode;
        out->tapCount = (UCHAR)r->OutCount;
        for (ULONG j = 0; j < r->OutCount; ++j)
            out->tap[j] = (USHORT)(r->Out[j].Scan + 256u * r->Out[j].Extended);
        break;
    }
}
