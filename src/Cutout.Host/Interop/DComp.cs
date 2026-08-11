using System.Runtime.InteropServices;

namespace Cutout.Interop;

/// <summary>
/// Minimal DirectComposition interop.
///
/// ADR 0003 left the choice between <c>Windows.UI.Composition</c> and raw
/// DirectComposition open. Raw DComp wins here for one decisive reason: a WinRT
/// <c>Compositor</c> throws unless a <c>DispatcherQueueController</c> exists on the
/// calling thread, and WPF's <c>Dispatcher</c> is not one — so the WinRT path would mean
/// standing up CoreMessaging plumbing on the UI thread purely to satisfy a constructor.
/// DComp has no such requirement and its surface here is three interfaces.
///
/// <see cref="ICoreWebView2CompositionController.RootVisualTarget"/> accepts an
/// <c>IDCompositionVisual</c> directly, so nothing is lost by avoiding WinRT.
/// </summary>
internal static partial class DComp
{
    /// <summary>
    /// Creates a composition device. Passing null for the DXGI device lets DComp pick a
    /// default adapter, which is what a panel compositing a handful of visuals wants —
    /// there is no reason to own a D3D device for this.
    /// </summary>
    [LibraryImport("dcomp.dll", EntryPoint = "DCompositionCreateDevice")]
    internal static partial int DCompositionCreateDevice(
        nint dxgiDevice, in Guid iid, out nint dcompositionDevice);

    internal static readonly Guid IID_IDCompositionDevice =
        new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
}

[ComImport]
[Guid("C37EA93A-E7AA-450D-B16F-9746CB0407F3")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDCompositionDevice
{
    /// <summary>Applies every pending change atomically. Nothing is visible until this runs.</summary>
    [PreserveSig] int Commit();

    [PreserveSig] int WaitForCommitCompletion();
    [PreserveSig] int GetFrameStatistics(nint statistics);

    /// <summary>
    /// Binds the visual tree to a window. <paramref name="topmost"/> selects which of the
    /// window's two composition targets is used; false places the tree beneath any
    /// redirection surface, which is irrelevant for a NOREDIRECTIONBITMAP window since it
    /// has none.
    /// </summary>
    [PreserveSig] int CreateTargetForHwnd(
        nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IDCompositionTarget target);

    [PreserveSig] int CreateVisual(out IDCompositionVisual visual);

    // The remaining members are unused but must be declared: a COM vtable is positional,
    // so omitting them would silently misalign every method after this point.
    [PreserveSig] int CreateSurface(uint w, uint h, int pixelFormat, int alphaMode, out nint surface);
    [PreserveSig] int CreateVirtualSurface(uint w, uint h, int pixelFormat, int alphaMode, out nint surface);
    [PreserveSig] int CreateSurfaceFromHandle(nint handle, out nint surface);
    [PreserveSig] int CreateSurfaceFromHwnd(nint hwnd, out nint surface);
    [PreserveSig] int CreateTranslateTransform(out nint transform);
    [PreserveSig] int CreateScaleTransform(out nint transform);
    [PreserveSig] int CreateRotateTransform(out nint transform);
    [PreserveSig] int CreateSkewTransform(out nint transform);
    [PreserveSig] int CreateMatrixTransform(out nint transform);
    [PreserveSig] int CreateTransformGroup(nint transforms, uint elements, out nint transformGroup);
    [PreserveSig] int CreateTranslateTransform3D(out nint transform3D);
    [PreserveSig] int CreateScaleTransform3D(out nint transform3D);
    [PreserveSig] int CreateRotateTransform3D(out nint transform3D);
    [PreserveSig] int CreateMatrixTransform3D(out nint transform3D);
    [PreserveSig] int CreateTransform3DGroup(nint transforms3D, uint elements, out nint transform3DGroup);
    [PreserveSig] int CreateEffectGroup(out nint effectGroup);
    [PreserveSig] int CreateRectangleClip(out nint clip);
    [PreserveSig] int CreateAnimation(out nint animation);
    [PreserveSig] int CheckDeviceState(out int pfValid);
}

[ComImport]
[Guid("eacdd04c-117e-4e17-88f4-d1b12b0e3d89")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDCompositionTarget
{
    [PreserveSig] int SetRoot(IDCompositionVisual? visual);
}

[ComImport]
[Guid("4d93059d-097b-4651-9a60-f0f25116e2f3")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDCompositionVisual
{
    [PreserveSig] int SetOffsetX(nint animation);
    [PreserveSig] int SetOffsetX(float offsetX);
    [PreserveSig] int SetOffsetY(nint animation);
    [PreserveSig] int SetOffsetY(float offsetY);
    [PreserveSig] int SetTransform(nint animation);
    [PreserveSig] int SetTransformObject(nint transform);
    [PreserveSig] int SetTransformParent(nint visual);
    [PreserveSig] int SetEffect(nint effect);
    [PreserveSig] int SetBitmapInterpolationMode(int mode);
    [PreserveSig] int SetBorderMode(int mode);
    [PreserveSig] int SetClip(nint animation);
    [PreserveSig] int SetClipObject(nint clip);
    [PreserveSig] int SetContent(nint content);
    [PreserveSig] int AddVisual(IDCompositionVisual visual,
        [MarshalAs(UnmanagedType.Bool)] bool insertAbove, IDCompositionVisual? referenceVisual);
    [PreserveSig] int RemoveVisual(IDCompositionVisual visual);
    [PreserveSig] int RemoveAllVisuals();
    [PreserveSig] int SetCompositeMode(int compositeMode);
}
