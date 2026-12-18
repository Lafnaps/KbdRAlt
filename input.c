// SPDX-License-Identifier: AGPL-3.0-or-later
#include "kbdralt.h"
C_ASSERT(sizeof(KgPacket) == sizeof(KEYBOARD_INPUT_DATA));
C_ASSERT(FIELD_OFFSET(KgPacket, extra) == FIELD_OFFSET(KEYBOARD_INPUT_DATA, ExtraInformation));

static ULONGLONG nowMs(void)
{
    ULONGLONG counter;
    return KeQueryInterruptTimePrecise(&counter) / 10000;
}

// Called under KbdConfigLock. Keep the configuration stable until delivery completes.
static void busy(PDEVICE_EXTENSION d)
{
    BOOLEAN value = d->Input.down || d->Input.count || d->Draining;
    if (d->Busy == value) return;
    d->Busy = value;
    if (value) ++KbdKeysDown;
    else if (--KbdKeysDown == 0 && KbdConfigPending)
        KeSetEvent(&KbdConfigWake, IO_NO_INCREMENT, FALSE);
}

static void arm(PDEVICE_EXTENSION d)
{
    if (d->Stopping) return;
    ULONGLONG now = nowMs(), at = KgDeadline(&d->Input);
    if (d->Input.count && !d->Draining && (!at || at < now || at > now + 8)) at = now + 8;
    if (at == d->TimerAt) return;
    d->TimerAt = at;
    if (!at) { WdfTimerStop(d->Timer, FALSE); return; }
    WdfTimerStart(d->Timer, WDF_REL_TIMEOUT_IN_MS((LONGLONG)(at > now ? at - now : 1)));
}

// Only one caller delivers a device queue at a time. Must be entered at DISPATCH_LEVEL.
static void drain(PDEVICE_EXTENSION d)
{
    KgPacket batch[32];
    KeAcquireSpinLockAtDpcLevel(&KbdConfigLock);
    if (d->Draining || d->Stopping || !d->UpperConnectData.ClassService || !d->Input.count) {
        arm(d);
        KeReleaseSpinLockFromDpcLevel(&KbdConfigLock);
        return;
    }
    d->Draining = TRUE;
    KeClearEvent(&d->Idle);
    CONNECT_DATA upper = d->UpperConnectData;
    for (;;) {
        ULONG n = KgPeek(&d->Input, batch, RTL_NUMBER_OF(batch));
        if (!n || d->Stopping) break;
        ULONG consumed = 0;
        KeReleaseSpinLockFromDpcLevel(&KbdConfigLock);
        ((PSERVICE_CALLBACK_ROUTINE)upper.ClassService)(upper.ClassDeviceObject,
            (PKEYBOARD_INPUT_DATA)batch, (PKEYBOARD_INPUT_DATA)(batch + n), &consumed);
        KeAcquireSpinLockAtDpcLevel(&KbdConfigLock);
        KgConsume(&d->Input, min(consumed, n));
        if (consumed < n) break;
    }
    d->Draining = FALSE;
    busy(d);
    arm(d);
    KeSetEvent(&d->Idle, IO_NO_INCREMENT, FALSE);
    KeReleaseSpinLockFromDpcLevel(&KbdConfigLock);
}

void KbdRAltServiceCallback(_In_ PDEVICE_OBJECT object, _In_ PKEYBOARD_INPUT_DATA start,
    _In_ PKEYBOARD_INPUT_DATA end, _Inout_ PULONG consumed)
{
    PDEVICE_EXTENSION d = DeviceGetContext(WdfWdmDeviceGetWdfDeviceHandle(object));
    *consumed = 0;
    for (PKEYBOARD_INPUT_DATA p = start; p < end; ++p) {
        KeAcquireSpinLockAtDpcLevel(&KbdConfigLock);
        if (d->Stopping || !d->UpperConnectData.ClassService) {
            *consumed += (ULONG)(end - p);
            KeReleaseSpinLockFromDpcLevel(&KbdConfigLock);
            return;
        }
        int ok = KgInput(&d->Input, KbdLookup, d, (const KgPacket *)p, nowMs());
        busy(d);
        KeReleaseSpinLockFromDpcLevel(&KbdConfigLock);
        drain(d);
        if (!ok) break;
        ++*consumed;
    }
}

void KbdInputTimer(WDFTIMER timer)
{
    PDEVICE_EXTENSION d = DeviceGetContext((WDFDEVICE)WdfTimerGetParentObject(timer));
    KeAcquireSpinLockAtDpcLevel(&KbdConfigLock);
    d->TimerAt = 0;
    if (!d->Stopping) KgAdvance(&d->Input, nowMs());
    busy(d);
    KeReleaseSpinLockFromDpcLevel(&KbdConfigLock);
    drain(d);
}

NTSTATUS KbdEnterD0(WDFDEVICE device, WDF_POWER_DEVICE_STATE previous)
{
    KIRQL irql;
    UNREFERENCED_PARAMETER(previous);
    KeAcquireSpinLock(&KbdConfigLock, &irql);
    DeviceGetContext(device)->Stopping = FALSE;
    KeReleaseSpinLock(&KbdConfigLock, irql);
    return STATUS_SUCCESS;
}

void KbdStopInput(PDEVICE_EXTENSION d)
{
    KIRQL irql;
    KeWaitForSingleObject(&d->StopMutex, Executive, KernelMode, FALSE, NULL);
    KeAcquireSpinLock(&KbdConfigLock, &irql);
    d->Stopping = TRUE;
    KeReleaseSpinLock(&KbdConfigLock, irql);
    WdfTimerStop(d->Timer, TRUE);
    KeWaitForSingleObject(&d->Idle, Executive, KernelMode, FALSE, NULL);

    // Deliver queued output first. Release owned outputs while the connection still exists.
    KeAcquireSpinLock(&KbdConfigLock, &irql);
    CONNECT_DATA upper = d->UpperConnectData;
    if (upper.ClassService) {
        KgPacket batch[32];
        unsigned index = 0;
        for (;;) {
            unsigned n = KgPeek(&d->Input, batch, RTL_NUMBER_OF(batch));
            BOOLEAN queued = n != 0;
            if (!queued) {
                while (index < KG_KEYS && n < RTL_NUMBER_OF(batch)) {
                    unsigned key = index++;
                    if (!d->Input.owners[key]) continue;
                    KgPacket packet = {0};
                    packet.scan = (USHORT)(key & 255);
                    packet.flags = KG_BREAK | (key & 256 ? KG_E0 : 0);
                    batch[n++] = packet;
                }
            }
            if (!n) break;
            KeReleaseSpinLockFromDpcLevel(&KbdConfigLock);
            ULONG accepted = 0;
            ((PSERVICE_CALLBACK_ROUTINE)upper.ClassService)(upper.ClassDeviceObject,
                (PKEYBOARD_INPUT_DATA)batch, (PKEYBOARD_INPUT_DATA)(batch + n), &accepted);
            KeAcquireSpinLockAtDpcLevel(&KbdConfigLock);
            if (queued) KgConsume(&d->Input, min(accepted, n));
            if (accepted < n) break; // the stack is leaving D0
        }
    }
    RtlZeroMemory(&d->Input, sizeof(d->Input));
    d->TimerAt = 0;
    busy(d);
    KeReleaseSpinLock(&KbdConfigLock, irql);
    KeReleaseMutex(&d->StopMutex, FALSE);
}
