using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace Lims.Desktop.Planning;

internal static partial class PlanningUi
{
    private static Window? _mainWindow;
    private static readonly Dictionary<string,Window> OpenWindows=new(StringComparer.Ordinal);
    public static Action<string>? Diagnostic {get;set;}

    public static void RegisterMainWindow(Window window)
    {
        if(ReferenceEquals(window,_mainWindow))return;
        _mainWindow=window;
        Track(window);
        window.Closed+=(_,_)=>_mainWindow=null;
    }

    // Check identity before constructing: constructors may start readers, timers or requests.
    public static bool TryActivateWindow(string key)
    {
        if(!OpenWindows.TryGetValue(key,out var existing))return false;
        Diagnostic?.Invoke("Reactivando ventana "+key);Activate(existing);return true;
    }

    public static Window ShowWindow(string key,Func<Window> create,Action<Window>? track=null,Action<Window>? reactivated=null)
    {
        if(OpenWindows.TryGetValue(key,out var existing)){Diagnostic?.Invoke("Reactivando ventana "+key);Activate(existing);reactivated?.Invoke(existing);return existing;}
        Diagnostic?.Invoke("Abriendo ventana "+key);
        var window=create();
        OpenWindows.Add(key,window);
        window.Closed+=(_,_)=>OpenWindows.Remove(key);
        if(track is null)Track(window);else track(window);
        Activate(window);
        return window;
    }

    public static void Activate(Window window)
    {
        var handle=WinRT.Interop.WindowNative.GetWindowHandle(window);
        if(IsIconic(handle))_ = ShowWindowNative(handle,9);
        window.Activate();
        _ = SetForegroundWindow(handle);
    }

    public static void CloseChildren()
    {
        foreach(var window in Windows.ToArray())
            if(!ReferenceEquals(window,_mainWindow))window.Close();
    }

    private static void SetOwner(Window window,Window owner)
    {
        // Owned windows stay above LIMS, without becoming topmost over other applications.
        _ = SetWindowLongPtrW(WinRT.Interop.WindowNative.GetWindowHandle(window),-8,
            WinRT.Interop.WindowNative.GetWindowHandle(owner));
    }

    [LibraryImport("user32.dll")]
    private static partial nint SetWindowLongPtrW(nint window,int index,nint value);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll",EntryPoint="ShowWindow")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindowNative(nint window,int command);
}
