using System.Runtime.InteropServices;
using DreamPlayer.Services;

namespace DreamPlayer.Core;

[StructLayout(LayoutKind.Sequential)]
internal struct FFIModInfo
{
    public nint Path, Name, Version, Author, Description;
    public uint State;
    public byte IsStatic;
    public uint Error;
    public nint ErrorMessage;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FFIModTab
{
    public nint Title, Elements;
    public nuint Length;
}

[StructLayout(LayoutKind.Sequential)]
internal struct FFIModElement
{
    public uint Kind;
    public nint A, B, C, D, E, F;
}

internal static unsafe partial class Native
{
    [LibraryImport(Lib, EntryPoint = "mods_set_error_listener")]
    internal static partial uint ModsSetErrorListener(delegate* unmanaged[Cdecl]<nint, uint, nint, void> callback);

    [LibraryImport(Lib, EntryPoint = "mods_get_list")]
    internal static partial uint ModsGetList(out FFIStringList list);
    [LibraryImport(Lib, EntryPoint = "mods_free_list")]
    internal static partial void ModsFreeList(FFIStringList list);
    [LibraryImport(Lib, EntryPoint = "mods_rescan")]
    internal static partial uint ModsRescan();
    [LibraryImport(Lib, EntryPoint = "mods_add", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsAdd(string path);
    [LibraryImport(Lib, EntryPoint = "mods_remove", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsRemove(string path);
    [LibraryImport(Lib, EntryPoint = "mods_start", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsStart(string path);
    [LibraryImport(Lib, EntryPoint = "mods_stop", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsStop(string path);
    [LibraryImport(Lib, EntryPoint = "mods_start_all")]
    internal static partial uint ModsStartAll();
    [LibraryImport(Lib, EntryPoint = "mods_stop_all")]
    internal static partial uint ModsStopAll();
    [LibraryImport(Lib, EntryPoint = "mods_get_actions", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsGetActions(string path, uint place, out FFIStringList list);
    [LibraryImport(Lib, EntryPoint = "mods_free_strings")]
    internal static partial void ModsFreeStrings(FFIStringList list);
    [LibraryImport(Lib, EntryPoint = "mods_call_action", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsCallAction(string path, uint place, uint index, ulong target);
    [LibraryImport(Lib, EntryPoint = "mods_get_tab_count", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsGetTabCount(string path, out uint count);
    [LibraryImport(Lib, EntryPoint = "mods_get_tab", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsGetTab(string path, uint index, out nint tab);
    [LibraryImport(Lib, EntryPoint = "mods_activate", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial uint ModsActivate(string path, nint element, ulong target);
}

internal static unsafe class Mods
{
    internal static bool Available { get; private set; }

    internal static void Detect(nint library)
    {
        Available = new[] { "mods_get_list", "mods_free_list", "mods_rescan", "mods_add", "mods_remove",
            "mods_start", "mods_stop", "mods_start_all", "mods_stop_all", "mods_get_actions",
            "mods_free_strings", "mods_call_action", "mods_get_tab_count", "mods_get_tab",
            "mods_activate", "mods_set_error_listener" }
            .All(name => NativeLibrary.TryGetExport(library, name, out _));
    }

    internal static void Initialize()
    {
        if (!Available)
            return;
        Report("mods_set_error_listener", Native.ModsSetErrorListener(&OnError));
        foreach (var path in AppSettings.Current.ModFiles)
        {
            var status = Native.ModsAdd(path);
            if (status != 6) // AlreadyAdded: the core also scans its own mods folder.
                Report($"mods_add({path})", status);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnError(nint path, uint code, nint message)
    {
        CoreLog.Error("mods", $"{Native.Str(path)} · {code} · {Native.Str(message)}");
        App.UI.TryEnqueue(() => Changed?.Invoke());
    }

    internal sealed record Info(string Path, string Name, string Version, string? Author,
        string? Description, uint State, bool IsStatic, string? Error);
    internal sealed record Tab(string Path, uint Index, string Title);

    public static IReadOnlyList<Info> List()
    {
        if (!CoreApi.Initialized || !Available || Native.ModsGetList(out var list) != 0)
            return [];
        try
        {
            var result = new List<Info>();
            foreach (var item in new ReadOnlySpan<FFIModInfo>((void*)list.Ptr, checked((int)list.Len)))
                if (Native.Str(item.Path) is { } path)
                    result.Add(new(path, Native.Str(item.Name) ?? path, Native.Str(item.Version) ?? "",
                        Native.Str(item.Author), Native.Str(item.Description), item.State,
                        item.IsStatic != 0, Native.Str(item.ErrorMessage)));
            return result;
        }
        finally { Native.ModsFreeList(list); }
    }

    public static IEnumerable<Tab> Tabs(Info info)
    {
        var result = new List<Tab>();
        if (info.State != 1 || Native.ModsGetTabCount(info.Path, out var count) != 0)
            return result;
        for (uint i = 0; i < count; i++)
            if (Native.ModsGetTab(info.Path, i, out var address) == 0 && address != 0)
                result.Add(new(info.Path, i, Native.Str(((FFIModTab*)address)->Title) ?? info.Name));
        return result;
    }

    public static string[] Actions(string path, uint place)
    {
        if (Native.ModsGetActions(path, place, out var list) != 0)
            return [];
        try { return Strings(list.Ptr, list.Len); }
        finally { Native.ModsFreeStrings(list); }
    }

    internal static string[] Strings(nint pointer, nuint length)
    {
        if (pointer == 0)
            return [];
        var values = new string[checked((int)length)];
        var strings = (nint*)pointer;
        for (var i = 0; i < values.Length; i++)
            values[i] = Native.Str(strings[i]) ?? "";
        return values;
    }

    internal static uint Add(string path)
    {
        var status = Native.ModsAdd(path);
        if (status == 0 && !AppSettings.Current.ModFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            AppSettings.Current.ModFiles.Add(path);
            AppSettings.Save();
        }
        return status;
    }

    internal static uint Remove(string path)
    {
        var status = Native.ModsRemove(path);
        if (status == 0 && AppSettings.Current.ModFiles.RemoveAll(p =>
                string.Equals(WindowsPath(p), WindowsPath(path), StringComparison.OrdinalIgnoreCase)) > 0)
            AppSettings.Save();
        return status;
    }

    private static string WindowsPath(string path)
    {
        const string extended = @"\\?\";
        const string unc = @"\\?\UNC\";
        if (path.StartsWith(unc, StringComparison.OrdinalIgnoreCase))
            return @"\\" + path[unc.Length..];
        return path.StartsWith(extended, StringComparison.Ordinal) ? path[extended.Length..] : path;
    }

    public static event Action? Changed;

    public static void Report(string operation, uint status)
    {
        if (status != 0)
            CoreLog.Error("mods", $"{operation}: {status}");
        Changed?.Invoke();
    }
}
