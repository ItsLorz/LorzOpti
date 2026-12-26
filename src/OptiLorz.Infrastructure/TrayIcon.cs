using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

/// <summary>Une ligne du menu. Sans action, elle est grisée ; sans texte, c'est un séparateur.</summary>
public sealed record TrayItem(string Text, Action? Action = null, bool IsDefault = false);

/// <summary>
/// Icône près de l'horloge, faite directement avec Windows : ni WPF ni WinForms ne sont chargés pour elle.
/// Elle vit sur le fil qui l'attend déjà : aucun fil ni minuterie de plus.
/// </summary>
public sealed unsafe partial class TrayIcon : IDisposable
{
    private const uint Callback = 0x8001, RefreshMessage = 0x8002, ContextMenu = 0x007B, LeftUp = 0x0202, KeySelect = 0x0401, NullMessage = 0;
    private const uint AddIcon = 0, ModifyIcon = 1, DeleteIcon = 2, SetVersion = 4;
    private const uint HasMessage = 1, HasIcon = 2, HasTip = 4, ShowTip = 0x80;
    private const uint Grayed = 1, Separator = 0x800, ReturnCommand = 0x100, RightButton = 2, AllInput = 0x04FF, InputAvailable = 4, Infinite = 0xFFFFFFFF;

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public Point At; public uint Private; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Size, Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu, Name, SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    private delegate nint WindowProc(nint window, uint message, nint w, nint l);

    private readonly WindowProc _procedure;
    private readonly Func<string> _tip;
    private readonly Func<IReadOnlyList<TrayItem>> _menu;
    private readonly Action _open;
    private readonly uint _taskbarCreated;
    private nint _window, _icon;

    /// <param name="tip">Texte affiché au survol, relu à chaque <see cref="Refresh"/>.</param>
    /// <param name="menu">Construit seulement lorsque l'utilisateur ouvre le menu.</param>
    /// <param name="open">Clic simple sur l'icône.</param>
    public TrayIcon(Func<string> tip, Func<IReadOnlyList<TrayItem>> menu, Action open)
    {
        (_tip, _menu, _open) = (tip, menu, open);
        _procedure = Handle;
        var instance = GetModuleHandle(0);
        // L'Explorateur envoie ce message lorsqu'il redémarre : l'icône doit alors être remise.
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        fixed (char* name = "OptiLorz.Tray")
        {
            var definition = new WindowClass { Size = (uint)sizeof(WindowClass), Procedure = Marshal.GetFunctionPointerForDelegate(_procedure), Instance = instance, Name = (nint)name };
            _ = RegisterClassEx(&definition);
            // Fenêtre ordinaire jamais affichée : une fenêtre « message seulement » ne reçoit pas TaskbarCreated.
            _window = CreateWindowEx(0, (nint)name, (nint)name, 0, 0, 0, 0, 0, 0, 0, instance, 0);
        }
        // 32512 : icône principale de l'exécutable, à la taille voulue par l'affichage.
        _icon = LoadImage(instance, 32512, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0);
        Send(AddIcon);
    }

    /// <summary>Vrai si Windows a accepté l'icône. Sans barre des tâches, OptiLorz continue simplement sans elle.</summary>
    public bool IsShown { get; private set; }

    /// <summary>Relit le texte au survol. Peut être appelé depuis n'importe quel fil.</summary>
    public void Refresh() { if (_window != 0) _ = PostMessage(_window, RefreshMessage, 0, 0); }

    /// <summary>Attend l'arrêt sans rien consommer, et répond à l'icône entre-temps.</summary>
    public void WaitFor(WaitHandle stop)
    {
        var handle = stop.SafeWaitHandle.DangerousGetHandle();
        while (MsgWaitForMultipleObjectsEx(1, &handle, Infinite, AllInput, InputAvailable) == 1)
        {
            while (PeekMessage(out var message, 0, 0, 0, 1) != 0) _ = DispatchMessage(in message);
            if (stop.WaitOne(0)) return;
        }
    }

    private nint Handle(nint window, uint message, nint w, nint l)
    {
        try
        {
            if (message == _taskbarCreated && _taskbarCreated != 0) { Send(AddIcon); return 0; }
            switch (message)
            {
                case RefreshMessage: Send(IsShown ? ModifyIcon : AddIcon); return 0;
                case Callback:
                    switch ((uint)l & 0xFFFF)
                    {
                        case LeftUp or KeySelect: _open(); break;
                        case ContextMenu: ShowMenu((short)(w & 0xFFFF), (short)((w >> 16) & 0xFFFF)); break;
                    }
                    return 0;
            }
        }
        // Une exception ne doit jamais traverser Windows.
        catch (Exception) { return 0; }
        return DefWindowProc(window, message, w, l);
    }

    private void ShowMenu(int x, int y)
    {
        var items = _menu();
        var menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                fixed (char* text = item.Text)
                    _ = item.Text.Length == 0 ? AppendMenu(menu, Separator, 0, 0) : AppendMenu(menu, item.Action is null ? Grayed : 0, (nuint)(i + 1), (nint)text);
                if (item.IsDefault) _ = SetMenuDefaultItem(menu, (uint)i, 1);
            }
            // Sans premier plan, le menu resterait ouvert après un clic ailleurs.
            _ = SetForegroundWindow(_window);
            var chosen = TrackPopupMenuEx(menu, ReturnCommand | RightButton, x, y, _window, 0);
            _ = PostMessage(_window, NullMessage, 0, 0);
            if (chosen > 0 && chosen <= items.Count) items[chosen - 1].Action?.Invoke();
        }
        finally { _ = DestroyMenu(menu); }
    }

    private void Send(uint action)
    {
        var data = new IconData { Size = (uint)sizeof(IconData), Window = _window, Id = 1, Flags = HasMessage | HasIcon | HasTip | ShowTip, Callback = Callback, Icon = _icon, Version = 4 };
        var tip = _tip();
        tip.AsSpan(0, Math.Min(tip.Length, 127)).CopyTo(new Span<char>(data.Tip, 127));
        var accepted = ShellNotifyIcon(action, &data) != 0;
        if (action == AddIcon)
        {
            IsShown = accepted;
            if (accepted) _ = ShellNotifyIcon(SetVersion, &data);
        }
    }

    public void Dispose()
    {
        if (_window == 0) return;
        Send(DeleteIcon);
        _ = DestroyWindow(_window);
        if (_icon != 0) _ = DestroyIcon(_icon);
        (_window, _icon) = (0, 0);
    }

    private const string User = "user32.dll";
    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")] private static partial int ShellNotifyIcon(uint action, IconData* data);
    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")] private static partial nint GetModuleHandle(nint name);
    [LibraryImport(User, EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint RegisterWindowMessage(string name);
    [LibraryImport(User, EntryPoint = "RegisterClassExW")] private static partial ushort RegisterClassEx(WindowClass* definition);
    [LibraryImport(User, EntryPoint = "CreateWindowExW")] private static partial nint CreateWindowEx(uint extended, nint type, nint title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [LibraryImport(User, EntryPoint = "DefWindowProcW")] private static partial nint DefWindowProc(nint window, uint message, nint w, nint l);
    [LibraryImport(User)] private static partial int DestroyWindow(nint window);
    [LibraryImport(User, EntryPoint = "LoadImageW")] private static partial nint LoadImage(nint instance, nint name, uint type, int width, int height, uint flags);
    [LibraryImport(User)] private static partial int DestroyIcon(nint icon);
    [LibraryImport(User)] private static partial int GetSystemMetrics(int index);
    [LibraryImport(User)] private static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wake, uint flags);
    [LibraryImport(User, EntryPoint = "PeekMessageW")] private static partial int PeekMessage(out Message message, nint window, uint min, uint max, uint remove);
    [LibraryImport(User, EntryPoint = "DispatchMessageW")] private static partial nint DispatchMessage(in Message message);
    [LibraryImport(User, EntryPoint = "PostMessageW")] private static partial int PostMessage(nint window, uint message, nint w, nint l);
    [LibraryImport(User)] private static partial nint CreatePopupMenu();
    [LibraryImport(User, EntryPoint = "AppendMenuW")] private static partial int AppendMenu(nint menu, uint flags, nuint id, nint text);
    [LibraryImport(User)] private static partial int SetMenuDefaultItem(nint menu, uint item, uint byPosition);
    [LibraryImport(User)] private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint area);
    [LibraryImport(User)] private static partial int DestroyMenu(nint menu);
    [LibraryImport(User)] private static partial int SetForegroundWindow(nint window);
}
