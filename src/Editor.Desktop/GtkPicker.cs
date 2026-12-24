using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace Editor.Desktop;

// With the GTK 3 fallback, Mutter may leave keyboard focus in the owner
// because the chooser runs on a different toolkit connection. Request normal
// window-manager activation from GTK itself, once the dialog has been mapped.
// Portal dialogs live in another process and are never touched.
internal static class GtkPicker
{
    const string Gtk="libgtk-3.so.0",Gdk="libgdk-3.so.0",Glib="libglib-2.0.so.0",Object="libgobject-2.0.so.0";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Callback(nint data);
    static readonly Callback Present=TryPresent;
    [DllImport(Glib)]static extern uint g_idle_add(Callback callback,nint data);
    [DllImport(Glib)]static extern void g_list_free(nint list);
    [DllImport(Object)]static extern int g_type_check_instance_is_a(nint widget,nuint type);
    [DllImport(Object)]static extern void g_object_unref(nint instance);
    [DllImport(Gtk)]static extern nuint gtk_file_chooser_get_type();
    [DllImport(Gtk)]static extern nint gtk_window_list_toplevels();
    [DllImport(Gtk)]static extern nint gtk_widget_get_window(nint widget);
    [DllImport(Gtk)]static extern int gtk_widget_get_mapped(nint widget);
    [DllImport(Gtk)]static extern void gtk_window_present_with_time(nint window,uint time);
    [DllImport(Gdk)]static extern nuint gdk_x11_window_get_type();
    [DllImport(Gdk)]static extern nint gdk_x11_window_get_xid(nint window);
    [DllImport(Gdk)]static extern uint gdk_x11_get_server_time(nint window);
    [DllImport(Gdk)]static extern nint gdk_window_get_screen(nint window);
    [DllImport(Gdk)]static extern nint gdk_screen_get_active_window(nint screen);

    static int TryPresent(nint owner)
    {
        try
        {
            var list=gtk_window_list_toplevels();
            try
            {
                for(var node=list;node!=0;node=Marshal.ReadIntPtr(node,IntPtr.Size))
                {
                    var widget=Marshal.ReadIntPtr(node);
                    if(g_type_check_instance_is_a(widget,gtk_file_chooser_get_type())==0||gtk_widget_get_mapped(widget)==0)continue;
                    var surface=gtk_widget_get_window(widget);
                    if(surface==0||g_type_check_instance_is_a(surface,gdk_x11_window_get_type())==0)continue;
                    var active=gdk_screen_get_active_window(gdk_window_get_screen(surface));
                    if(active==0)continue;
                    try
                    {
                        if(gdk_x11_window_get_xid(active)==owner)
                        {
                            gtk_window_present_with_time(widget,gdk_x11_get_server_time(surface));
                        }
                    }
                    finally{g_object_unref(active);}
                    break;
                }
            }
            finally{g_list_free(list);}
        }
        catch(Exception){ /* GTK activation is optional. Exceptions cannot cross a native callback. */ }
        return 0;
    }
    public static async Task<T> Observe<T>(Window parent,Task<T> request)
    {
        if(OperatingSystem.IsLinux()&&!request.IsCompleted&&parent.TryGetPlatformHandle()?.Handle is { } owner&&owner!=0)
        {
            try
            {
                if(await Task.WhenAny(request,Task.Delay(350))!=request&&!request.IsCompleted&&
                    File.ReadLines("/proc/self/maps").Any(line=>line.Contains("/libgtk-3.so.",StringComparison.Ordinal)))
                {
                    g_idle_add(Present,owner);
                }
            }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException){ }
        }
        return await request;
    }
}
