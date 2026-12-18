// SPDX-License-Identifier: AGPL-3.0-or-later
#include "kbdralt.h"

VOID
KbdRAltFillDefault(
    _Out_ PKBDRALT_RULETABLE table
    )
{
    RtlZeroMemory(table, sizeof(*table));
    table->Count = 1;
    table->Rule[0].InScan       = SCAN_ALT;
    table->Rule[0].InExtended   = 1;
    table->Rule[0].Mode         = KbdRAltModeChord;
    table->Rule[0].OutCount     = 2;
    table->Rule[0].Out[0].Scan  = SCAN_ALT;    // LAlt
    table->Rule[0].Out[0].Extended = 0;
    table->Rule[0].Out[1].Scan  = SCAN_SHIFT;  // LShift
    table->Rule[0].Out[1].Extended = 0;
}

//
// Validate a single rule. Returns FALSE if the rule must not be executed.
//
static BOOLEAN
KbdRAltRuleIsSane(
    _In_ const KBDRALT_RULE *r
    )
{
    ULONG i;

    if (r->Mode >= KbdRAltModeMax) {
        return FALSE;
    }
    // The reserved field must be zero. That lets a future version give it meaning
    // (per-device scoping, for instance) and be sure old blobs are not misread.
    if (r->Reserved != 0) {
        return FALSE;
    }
    // The extended flag must be exactly 0 or 1: the comparison in FindRule is exact,
    // so a value of 2 would silently make the rule unreachable.
    if (r->InExtended > 1) {
        return FALSE;
    }
    if (r->OutCount == 0 || r->OutCount > KBDRALT_MAX_OUT_PER_RULE) {
        return FALSE;
    }
    // A key-for-key substitution must produce exactly one key, otherwise it is
    // ambiguous what to emit on make and what on break.
    if (r->Mode == KbdRAltModeRemap && r->OutCount != 1) {
        return FALSE;
    }
    // A set-1 scan code is one byte. Zero is not valid on either side.
    if (r->InScan == 0 || r->InScan > 0xFF) {
        return FALSE;
    }
    for (i = 0; i < r->OutCount; i++) {
        if (r->Out[i].Scan == 0 || r->Out[i].Scan > 0xFF) {
            return FALSE;
        }
        if (r->Out[i].Extended > 1) {
            return FALSE;
        }
    }
    return TRUE;
}

//
// Two rules for the same input key is almost certainly a typo in the configuration.
// The first one would win while the author expected the second, and the cause would
// take a long time to find. Reject the whole table instead.
//
static BOOLEAN
KbdRAltHasDuplicateInputs(
    _In_reads_(count) const KBDRALT_RULE *rules,
    _In_ ULONG count
    )
{
    ULONG i, j;

    for (i = 0; i < count; i++) {
        for (j = i + 1; j < count; j++) {
            if (rules[i].InScan == rules[j].InScan &&
                rules[i].InExtended == rules[j].InExtended) {
                return TRUE;
            }
        }
    }
    return FALSE;
}

//

NTSTATUS
KbdRAltParseRules(const VOID *data, ULONG length, PKBDRALT_RULETABLE table)
{
    const KBDRALT_RULES *blob = data;
    const ULONG header = FIELD_OFFSET(KBDRALT_RULES, Rule);
    if (length < header || blob->Version != KBDRALT_RULES_VERSION ||
        !blob->Count || blob->Count > KBDRALT_MAX_RULES ||
        length != header + blob->Count * sizeof(KBDRALT_RULE))
        return STATUS_DATA_ERROR;
    for (ULONG i = 0; i < blob->Count; ++i)
        if (!KbdRAltRuleIsSane(&blob->Rule[i])) return STATUS_DATA_ERROR;
    if (KbdRAltHasDuplicateInputs(blob->Rule, blob->Count)) return STATUS_DATA_ERROR;
    table->Count = blob->Count;
    RtlCopyMemory(table->Rule, blob->Rule, table->Count * sizeof(KBDRALT_RULE));
    return STATUS_SUCCESS;
}
