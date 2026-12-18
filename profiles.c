// SPDX-License-Identifier: AGPL-3.0-or-later
#include <ntifs.h>
#include "kbdralt.h"
#include <initguid.h>
#include <devpkey.h>
#include <ntstrsafe.h>

#define CONFIG_TAG 'pRbK'
#define MAX_ID_CHARS 200
#define MAX_RULE_BYTES (8 + KBDRALT_MAX_RULES * sizeof(KBDRALT_RULE))
#define PREVIEW_TICKS (15LL * 10000000)
enum { SourceDefault, SourceGlobal, SourceDevice, SourceBypass, SourceTrial = 8 };

KSPIN_LOCK KbdConfigLock;
KEVENT KbdConfigWake;
ULONG KbdKeysDown;
BOOLEAN KbdConfigPending;
static LIST_ENTRY Devices;
static KMUTEX DeviceListMutex;
static KEVENT Stop;
static HANDLE Thread;
static WDFKEY Parameters;
static WDFKEY Runtime;
static BOOLEAN Initialized;
static LONGLONG NextExpiry;
typedef struct {
    LONGLONG Expiry;
    UCHAR Blob[MAX_RULE_BYTES];
} TRIAL_DATA;
static TRIAL_DATA Scratch; // serialized with DeviceListMutex
static KBDRALT_RULETABLE Overrides;
static NTSTATUS Resolve(PDEVICE_EXTENSION dev);
static KEVENT ThreadReady;
static NTSTATUS WatchStatus;

static VOID LockList(VOID)
{
    KeWaitForSingleObject(&DeviceListMutex, Executive, KernelMode, FALSE, NULL);
}

NTSTATUS KbdLeaveD0(WDFDEVICE device, WDF_POWER_DEVICE_STATE target)
{
    UNREFERENCED_PARAMETER(target);
    KbdStopInput(DeviceGetContext(device));
    return STATUS_SUCCESS;
}

NTSTATUS KbdAttachProfile(WDFDEVICE device)
{
    PDEVICE_EXTENSION dev = DeviceGetContext(device);
    WDF_DEVICE_PROPERTY_DATA property;
    WDF_OBJECT_ATTRIBUTES attr;
    DEVPROPTYPE type;
    WDF_DEVICE_PROPERTY_DATA_INIT(&property, &DEVPKEY_Device_InstanceId);
    WDF_OBJECT_ATTRIBUTES_INIT(&attr);
    attr.ParentObject = device;
    NTSTATUS status = WdfDeviceAllocAndQueryPropertyEx(device, &property, PagedPool,
        &attr, &dev->InstanceMemory, &type);
    if (NT_SUCCESS(status) && type == DEVPROP_TYPE_STRING) {
        size_t size;
        PWCHAR id = WdfMemoryGetBuffer(dev->InstanceMemory, &size);
        if (size >= 2 && size <= MAX_ID_CHARS * sizeof(WCHAR) && id[size/2 - 1] == 0)
            RtlInitUnicodeString(&dev->Instance, id);
    }
    LockList();
    dev->ConfigError = Resolve(dev);
    if (NT_SUCCESS(dev->ConfigError)) {
        KIRQL irql;
        KeAcquireSpinLock(&KbdConfigLock, &irql);
        if (!dev->Busy) {
            if (dev->CandidateSource & SourceTrial) {
                dev->BeforeTrial = dev->Active;
                dev->BeforeTrialSource = dev->ActiveSource;
            }
            dev->Active = dev->Candidate;
            dev->ActiveSource = dev->CandidateSource;
        }
        KeReleaseSpinLock(&KbdConfigLock, irql);
    }
    KbdBindAdvanced(dev);
    InsertTailList(&Devices, &dev->Link);
    dev->Linked = TRUE;
    KeReleaseMutex(&DeviceListMutex, FALSE);
    KeSetEvent(&KbdConfigWake, IO_NO_INCREMENT, FALSE);
    return STATUS_SUCCESS;
}

VOID KbdDetachProfile(WDFDEVICE device)
{
    PDEVICE_EXTENSION dev = DeviceGetContext(device);
    LockList();
    if (dev->Linked) {
        RemoveEntryList(&dev->Link);
        dev->Linked = FALSE;
        if (Runtime && dev->Instance.Length) WdfRegistryRemoveValue(Runtime, &dev->Instance);
    }
    KeReleaseMutex(&DeviceListMutex, FALSE);
    KbdLeaveD0(device, WdfPowerDeviceD3Final);
}

static NTSTATUS ReadRules(PCUNICODE_STRING name, BOOLEAN trial, PKBDRALT_RULETABLE table)
{
    ULONG length = 0, type = 0;
    NTSTATUS status = WdfRegistryQueryValue(Parameters, name, sizeof(Scratch), &Scratch, &length, &type);
    if (!NT_SUCCESS(status)) return status;
    if (type != REG_BINARY) return STATUS_DATA_ERROR;
    if (trial) {
        LARGE_INTEGER now;
        KeQuerySystemTimePrecise(&now);
        if (length < sizeof(LONGLONG)) return STATUS_DATA_ERROR;
        if (Scratch.Expiry <= now.QuadPart) return STATUS_OBJECT_NAME_NOT_FOUND;
        if (Scratch.Expiry > now.QuadPart + PREVIEW_TICKS) return STATUS_DATA_ERROR;
        if (!NextExpiry || Scratch.Expiry < NextExpiry) NextExpiry = Scratch.Expiry;
        return KbdRAltParseRules(Scratch.Blob, length - sizeof(LONGLONG), table);
    }
    return KbdRAltParseRules(&Scratch, length, table);
}

// Values are Rules or Device:<PnP instance ID>. A trial shadows only its saved profile.
static NTSTATUS ReadProfile(PCUNICODE_STRING target, PKBDRALT_RULETABLE table, PULONG source)
{
    WCHAR buffer[MAX_ID_CHARS + 22];
    UNICODE_STRING trial;
    RtlInitEmptyUnicodeString(&trial, buffer, sizeof(buffer));
    NTSTATUS status = RtlAppendUnicodeToString(&trial, L"Trial:");
    if (NT_SUCCESS(status)) status = RtlAppendUnicodeStringToString(&trial, target);
    if (!NT_SUCCESS(status)) return status;
    status = ReadRules(&trial, TRUE, table);
    if (status != STATUS_OBJECT_NAME_NOT_FOUND) {
        *source |= SourceTrial;
        return status;
    }
    return ReadRules(target, FALSE, table);
}

static NTSTATUS Resolve(PDEVICE_EXTENSION dev)
{
    DECLARE_CONST_UNICODE_STRING(bypassName, L"Bypass");
    DECLARE_CONST_UNICODE_STRING(rulesName, L"Rules");
    ULONG bypass = 0;
    NTSTATUS status = WdfRegistryQueryULong(Parameters, &bypassName, &bypass);
    if (status != STATUS_OBJECT_NAME_NOT_FOUND && !NT_SUCCESS(status)) return status;
    if (bypass > 1) return STATUS_DATA_ERROR;
    if (bypass) {
        dev->Candidate.Count = 0;
        dev->CandidateSource = SourceBypass;
        return STATUS_SUCCESS;
    }
    dev->CandidateSource = SourceGlobal;
    status = ReadProfile(&rulesName, &dev->Candidate, &dev->CandidateSource);
    if (status == STATUS_OBJECT_NAME_NOT_FOUND) {
        KbdRAltFillDefault(&dev->Candidate);
        dev->CandidateSource = SourceDefault;
    } else if (!NT_SUCCESS(status)) return status;

    if (!dev->Instance.Length) return STATUS_SUCCESS;
    WCHAR name[MAX_ID_CHARS + 9];
    UNICODE_STRING target;
    RtlInitEmptyUnicodeString(&target, name, sizeof(name));
    RtlAppendUnicodeToString(&target, L"Device:");
    status = RtlAppendUnicodeStringToString(&target, &dev->Instance);
    if (!NT_SUCCESS(status)) return status;
    ULONG source = SourceDevice | (dev->CandidateSource & SourceTrial);
    status = ReadProfile(&target, &Overrides, &source);
    if (status == STATUS_OBJECT_NAME_NOT_FOUND) return STATUS_SUCCESS;
    if (!NT_SUCCESS(status)) return status;
    for (ULONG i = 0; i < Overrides.Count; ++i) {
        const KBDRALT_RULE *rule = &Overrides.Rule[i];
        ULONG j = 0;
        for (; j < dev->Candidate.Count; ++j)
            if (dev->Candidate.Rule[j].InScan == rule->InScan &&
                dev->Candidate.Rule[j].InExtended == rule->InExtended) break;
        if (j == KBDRALT_MAX_RULES) return STATUS_BUFFER_OVERFLOW;
        if (j == dev->Candidate.Count) ++dev->Candidate.Count;
        dev->Candidate.Rule[j] = *rule;
    }
    dev->CandidateSource = source;
    return STATUS_SUCCESS;
}

static ULONG TableBytes(PKBDRALT_RULETABLE t)
{
    return FIELD_OFFSET(KBDRALT_RULETABLE, Rule) + t->Count * sizeof(KBDRALT_RULE);
}
static BOOLEAN Changed(PDEVICE_EXTENSION d)
{
    ULONG bytes = TableBytes(&d->Candidate);
    return (NT_SUCCESS(d->ConfigError) || d->RestoreBeforeTrial) && (d->ActiveSource != d->CandidateSource ||
        d->Active.Count != d->Candidate.Count ||
        RtlCompareMemory(&d->Candidate, &d->Active, bytes) != bytes);
}

static ULONG TableId(PKBDRALT_RULETABLE table)
{
    const UCHAR *bytes = (const UCHAR *)table;
    ULONG hash = 2166136261u;
    for (ULONG i = 0; i < TableBytes(table); ++i)
        hash = (hash ^ bytes[i]) * 16777619u;
    return hash;
}

static LONGLONG Reload(VOID)
{
    KIRQL irql;
    PLIST_ENTRY p;
    BOOLEAN changes = FALSE;
    LockList();
    NextExpiry = 0;
    for (p = Devices.Flink; p != &Devices; p = p->Flink) {
        PDEVICE_EXTENSION d = CONTAINING_RECORD(p, DEVICE_EXTENSION, Link);
        d->ConfigError = Resolve(d);
        d->RestoreBeforeTrial = !NT_SUCCESS(d->ConfigError) && (d->ActiveSource & SourceTrial) != 0;
        if (d->RestoreBeforeTrial) {
            d->Candidate = d->BeforeTrial;
            d->CandidateSource = d->BeforeTrialSource;
        }
        if (Changed(d)) changes = TRUE;
    }
    KeAcquireSpinLock(&KbdConfigLock, &irql);
    KbdConfigPending = changes && KbdKeysDown != 0;
    if (changes && !KbdKeysDown) {
        for (p = Devices.Flink; p != &Devices; p = p->Flink) {
            PDEVICE_EXTENSION d = CONTAINING_RECORD(p, DEVICE_EXTENSION, Link);
            if (!Changed(d)) continue;
            if (!(d->ActiveSource & SourceTrial) && (d->CandidateSource & SourceTrial)) {
                d->BeforeTrial = d->Active;
                d->BeforeTrialSource = d->ActiveSource;
            }
            RtlCopyMemory(&d->Active, &d->Candidate, TableBytes(&d->Candidate));
            d->ActiveSource = d->CandidateSource;
        }
    }
    KeReleaseSpinLock(&KbdConfigLock, irql);
    KbdRefreshAdvanced(Parameters, Runtime, &Devices, &NextExpiry);
    for (p = Devices.Flink; p != &Devices; p = p->Flink) {
        PDEVICE_EXTENSION d = CONTAINING_RECORD(p, DEVICE_EXTENSION, Link);
        if (Runtime && d->Instance.Length) {
            // Report configuration only. No keyboard input is exposed.
            ULONG data[4] = { d->ActiveSource, TableId(&d->Active),
                Changed(d), (ULONG)d->ConfigError };
            WdfRegistryAssignValue(Runtime, &d->Instance, REG_BINARY, sizeof(data), data);
        }
    }
    LONGLONG expiry = NextExpiry;
    KeReleaseMutex(&DeviceListMutex, FALSE);
    return expiry;
}

static VOID ConfigThread(PVOID argument)
{
    HANDLE eventHandle = NULL;
    PKEVENT changed = NULL;
    OBJECT_ATTRIBUTES attr;
    IO_STATUS_BLOCK iosb = {0};
    BOOLEAN armed = FALSE;
    UNREFERENCED_PARAMETER(argument);
    InitializeObjectAttributes(&attr, NULL, OBJ_KERNEL_HANDLE, NULL, NULL);
    NTSTATUS status = ZwCreateEvent(&eventHandle, EVENT_ALL_ACCESS, &attr, SynchronizationEvent, FALSE);
    if (NT_SUCCESS(status))
        status = ObReferenceObjectByHandle(eventHandle, SYNCHRONIZE, *ExEventObjectType,
            KernelMode, (PVOID *)&changed, NULL);
    if (NT_SUCCESS(status)) {
        PVOID events[3] = { &Stop, changed, &KbdConfigWake };
        for (;;) {
            if (!armed) {
                status = ZwNotifyChangeKey(WdfRegistryWdmGetHandle(Parameters), eventHandle,
                    NULL, NULL, &iosb, REG_NOTIFY_CHANGE_LAST_SET, FALSE, NULL, 0, TRUE);
                WatchStatus = status;
                if (!NT_SUCCESS(status)) break;
                armed = TRUE;
            }
            LARGE_INTEGER deadline;
            deadline.QuadPart = Reload();
            if (!KeReadStateEvent(&ThreadReady)) KeSetEvent(&ThreadReady, IO_NO_INCREMENT, FALSE);
            status = KeWaitForMultipleObjects(3, events, WaitAny, Executive, KernelMode, FALSE,
                deadline.QuadPart ? &deadline : NULL, NULL);
            if (status == STATUS_WAIT_0) break;
            if (status == STATUS_WAIT_1) armed = FALSE;
        }
    }
    // Closing the watched key cancels the outstanding notification. Its IOSB
    // and completion event must remain alive until the cancellation completes.
    if (!KeReadStateEvent(&ThreadReady)) {
        WatchStatus = status;
        KeSetEvent(&ThreadReady, IO_NO_INCREMENT, FALSE);
    }
    if (armed) {
        WdfRegistryClose(Parameters);
        Parameters = NULL;
    }
    if (armed && changed) KeWaitForSingleObject(changed, Executive, KernelMode, FALSE, NULL);
    if (changed) ObDereferenceObject(changed);
    if (eventHandle) ZwClose(eventHandle);
    PsTerminateSystemThread(STATUS_SUCCESS);
}

NTSTATUS KbdStartConfig(WDFDRIVER driver)
{
    OBJECT_ATTRIBUTES threadAttr;
    DECLARE_CONST_UNICODE_STRING(runtimeName, L"Runtime");
    InitializeListHead(&Devices);
    KeInitializeMutex(&DeviceListMutex, 0);
    KeInitializeSpinLock(&KbdConfigLock);
    KeInitializeEvent(&Stop, NotificationEvent, FALSE);
    KeInitializeEvent(&ThreadReady, NotificationEvent, FALSE);
    KeInitializeEvent(&KbdConfigWake, SynchronizationEvent, FALSE);
    Initialized = TRUE;
    NTSTATUS status = WdfDriverOpenParametersRegistryKey(driver, KEY_READ | KEY_CREATE_SUB_KEY | KEY_NOTIFY,
        WDF_NO_OBJECT_ATTRIBUTES, &Parameters);
    if (!NT_SUCCESS(status)) return status;
    status = WdfRegistryCreateKey(Parameters, &runtimeName, KEY_SET_VALUE, REG_OPTION_VOLATILE,
        NULL, WDF_NO_OBJECT_ATTRIBUTES, &Runtime);
    if (!NT_SUCCESS(status)) return status;
    KbdInitAdvanced(Runtime);
    InitializeObjectAttributes(&threadAttr, NULL, OBJ_KERNEL_HANDLE, NULL, NULL);
    status = PsCreateSystemThread(&Thread, SYNCHRONIZE, &threadAttr, NULL, NULL, ConfigThread, NULL);
    if (!NT_SUCCESS(status)) return status;
    KeWaitForSingleObject(&ThreadReady, Executive, KernelMode, FALSE, NULL);
    return NT_SUCCESS(WatchStatus) ? STATUS_SUCCESS : WatchStatus;
}

VOID KbdRAltEvtDriverCleanup(WDFOBJECT driver)
{
    UNREFERENCED_PARAMETER(driver);
    if (!Initialized) return;
    if (Thread) {
        KeSetEvent(&Stop, IO_NO_INCREMENT, FALSE);
        ZwWaitForSingleObject(Thread, FALSE, NULL);
        ZwClose(Thread);
        Thread = NULL;
    }
    if (Parameters) WdfRegistryClose(Parameters);
    if (Runtime) WdfRegistryClose(Runtime);
    KbdFreeAdvanced();
}

