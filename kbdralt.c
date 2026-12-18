// SPDX-License-Identifier: AGPL-3.0-or-later
// Copyright (c) 2026 Lafnaps

/*++
  kbdralt — implementation. See kbdralt.h.
--*/

#include "kbdralt.h"

#ifdef ALLOC_PRAGMA
#pragma alloc_text (INIT, DriverEntry)
#pragma alloc_text (PAGE, KbdRAltEvtDeviceAdd)
#endif

NTSTATUS
DriverEntry(
    _In_ PDRIVER_OBJECT DriverObject,
    _In_ PUNICODE_STRING RegistryPath
    )
{
    WDF_DRIVER_CONFIG config;
    NTSTATUS status;

    WDFDRIVER driver;
    WDF_OBJECT_ATTRIBUTES attr;

    WDF_DRIVER_CONFIG_INIT(&config, KbdRAltEvtDeviceAdd);

    WDF_OBJECT_ATTRIBUTES_INIT(&attr);
    attr.EvtCleanupCallback = KbdRAltEvtDriverCleanup;

    status = WdfDriverCreate(DriverObject,
                             RegistryPath,
                             &attr,
                             &config,
                             &driver);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    return KbdStartConfig(driver);
}

NTSTATUS
KbdRAltEvtDeviceAdd(
    _In_ WDFDRIVER Driver,
    _Inout_ PWDFDEVICE_INIT DeviceInit
    )
{
    WDF_OBJECT_ATTRIBUTES deviceAttributes;
    NTSTATUS status;
    WDFDEVICE hDevice;
    WDF_IO_QUEUE_CONFIG ioQueueConfig;
    PDEVICE_EXTENSION devExt;

    UNREFERENCED_PARAMETER(Driver);
    PAGED_CODE();

    //
    // We are a filter in the kbdclass stack.
    //
    WDF_PNPPOWER_EVENT_CALLBACKS power;
    WDF_PNPPOWER_EVENT_CALLBACKS_INIT(&power);
    power.EvtDeviceSelfManagedIoInit = KbdAttachProfile;
    power.EvtDeviceSelfManagedIoCleanup = KbdDetachProfile;
    power.EvtDeviceD0Entry = KbdEnterD0;
    power.EvtDeviceD0Exit = KbdLeaveD0;
    WdfDeviceInitSetPnpPowerEventCallbacks(DeviceInit, &power);
    WdfFdoInitSetFilter(DeviceInit);

    WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&deviceAttributes, DEVICE_EXTENSION);

    status = WdfDeviceCreate(&DeviceInit, &deviceAttributes, &hDevice);
    if (!NT_SUCCESS(status)) {
        return status;
    }

    devExt = DeviceGetContext(hDevice);
    devExt->WdfDevice = hDevice;
    KbdRAltFillDefault(&devExt->Active);
    KeInitializeEvent(&devExt->Idle, NotificationEvent, TRUE);
    KeInitializeMutex(&devExt->StopMutex, 0);
    WDF_TIMER_CONFIG timer;
    WDF_TIMER_CONFIG_INIT(&timer, KbdInputTimer);
    timer.AutomaticSerialization = FALSE;
    WDF_OBJECT_ATTRIBUTES timerAttr;
    WDF_OBJECT_ATTRIBUTES_INIT(&timerAttr);
    timerAttr.ParentObject = hDevice;
    status = WdfTimerCreate(&timer, &timerAttr, &devExt->Timer);
    if (!NT_SUCCESS(status)) return status;

    //
    // A queue only for IOCTL_INTERNAL_KEYBOARD_CONNECT (and other internal device
    // controls): on CONNECT we substitute the class driver's ServiceCallback.
    //
    WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&ioQueueConfig, WdfIoQueueDispatchParallel);
    ioQueueConfig.EvtIoInternalDeviceControl = KbdRAltEvtIoInternalDeviceControl;

    WDF_OBJECT_ATTRIBUTES queueAttr;
    WDF_OBJECT_ATTRIBUTES_INIT(&queueAttr);
    queueAttr.ExecutionLevel = WdfExecutionLevelPassive;
    status = WdfIoQueueCreate(hDevice,
                              &ioQueueConfig,
                              &queueAttr,
                              WDF_NO_HANDLE);
    return status;
}

VOID
KbdRAltEvtIoInternalDeviceControl(
    _In_ WDFQUEUE Queue,
    _In_ WDFREQUEST Request,
    _In_ size_t OutputBufferLength,
    _In_ size_t InputBufferLength,
    _In_ ULONG IoControlCode
    )
{
    PDEVICE_EXTENSION devExt;
    PVOID inputBuffer;
    PCONNECT_DATA connectData;
    NTSTATUS status = STATUS_SUCCESS;
    size_t length;
    WDFDEVICE hDevice;
    KIRQL irql;
    BOOLEAN forwardRequest = FALSE;
    WDF_REQUEST_SEND_OPTIONS options;
    WDFIOTARGET target;

    UNREFERENCED_PARAMETER(OutputBufferLength);
    UNREFERENCED_PARAMETER(InputBufferLength);

    hDevice = WdfIoQueueGetDevice(Queue);
    devExt = DeviceGetContext(hDevice);

    switch (IoControlCode) {

    //
    // The class driver (kbdclass) is attaching our stack as an input source.
    // Intercept its CONNECT_DATA: keep its ClassDeviceObject and ServiceCallback,
    // and substitute our own callback.
    //
    case IOCTL_INTERNAL_KEYBOARD_CONNECT:

        status = WdfRequestRetrieveInputBuffer(Request,
                                               sizeof(CONNECT_DATA),
                                               &inputBuffer,
                                               &length);
        if (!NT_SUCCESS(status)) {
            break;
        }
        connectData = inputBuffer;

        KeAcquireSpinLock(&KbdConfigLock, &irql);
        if (devExt->UpperConnectData.ClassService) {
            KeReleaseSpinLock(&KbdConfigLock, irql);
            status = STATUS_SHARING_VIOLATION;
            break;
        }
        devExt->UpperConnectData = *connectData;
        devExt->Stopping = FALSE;
        KeReleaseSpinLock(&KbdConfigLock, irql);

        connectData->ClassDeviceObject = WdfDeviceWdmGetDeviceObject(hDevice);
        // ClassService is declared PVOID, so assigning a function pointer directly
        // trips C4152. Cast explicitly through PVOID.
        connectData->ClassService = (PVOID)(ULONG_PTR)KbdRAltServiceCallback;

        forwardRequest = TRUE;
        break;

    //
    // DISCONNECT. The kbfiltr sample returns STATUS_NOT_IMPLEMENTED here and clears
    // nothing, which is a trap: a DISCONNECT followed by a CONNECT makes our CONNECT
    // handler see a non-empty ClassService and answer STATUS_SHARING_VIOLATION. The
    // class driver then fails to attach and the keyboard stays dead until reboot.
    //
    // Clear the state and pass the request down. Racing with in-flight input is safe:
    // ServiceCallback checks ClassService for NULL and simply swallows the packet
    // instead of dereferencing garbage.
    //
    case IOCTL_INTERNAL_KEYBOARD_DISCONNECT:
        KbdStopInput(devExt);
        KeAcquireSpinLock(&KbdConfigLock, &irql);
        RtlZeroMemory(&devExt->UpperConnectData, sizeof(devExt->UpperConnectData));
        KeReleaseSpinLock(&KbdConfigLock, irql);
        forwardRequest = TRUE;
        break;

    default:
        forwardRequest = TRUE;
        break;
    }

    if (!NT_SUCCESS(status)) {
        WdfRequestComplete(Request, status);
        return;
    }

    if (forwardRequest) {
        WDF_REQUEST_SEND_OPTIONS_INIT(&options, WDF_REQUEST_SEND_OPTION_SEND_AND_FORGET);
        target = WdfDeviceGetIoTarget(hDevice);

        if (!WdfRequestSend(Request, target, &options)) {
            status = WdfRequestGetStatus(Request);
            WdfRequestComplete(Request, status);
        }
        return;
    }

    WdfRequestComplete(Request, status);
}
