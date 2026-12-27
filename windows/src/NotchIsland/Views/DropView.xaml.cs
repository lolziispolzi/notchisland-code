using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NotchIsland.Interop;
using NotchIsland.Services;
using NotchIsland.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using WinRT;

namespace NotchIsland.Views;

public partial class DropView : UserControl
{
    private IslandViewModel? _vm;
    private Point? _dragStart;

    public DropView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            _vm = DataContext as IslandViewModel;
            if (_vm is null) return;
            _vm.Shelf.Items.CollectionChanged += (_, _) => Update();
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IslandViewModel.IsDropTargeted)) Update();
            };
            Update();
        };
    }

    private void Update()
    {
        if (_vm is null) return;
        var empty = _vm.Shelf.Items.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        FullState.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        Dash.Stroke = new SolidColorBrush(Color.FromArgb((byte)(_vm.IsDropTargeted ? 204 : 77), 255, 255, 255));
        FullState.Background = new SolidColorBrush(Color.FromArgb((byte)(_vm.IsDropTargeted ? 31 : 13), 255, 255, 255));
    }

    private void AddFiles(object sender, RoutedEventArgs e) => _vm?.Shelf.ChooseFiles();
    private void CopyToClipboard(object sender, RoutedEventArgs e) => _vm?.Shelf.CopyToClipboard();
    private void Clear(object sender, RoutedEventArgs e) => _vm?.Shelf.Clear();
    private void OtherFolder(object sender, RoutedEventArgs e) => _vm?.Shelf.ChooseFolder(move: false);
    private void MoveToFolder(object sender, RoutedEventArgs e) => _vm?.Shelf.ChooseFolder(move: true);

    private void CopyTo(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string folder }) _vm?.Shelf.Copy(folder);
    }

    private static string? MenuTarget(object sender) =>
        sender is MenuItem { Parent: ContextMenu { PlacementTarget: FrameworkElement { Tag: string tag } } } ? tag : null;

    private void CopyHere(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } folder) _vm?.Shelf.Copy(folder);
    }

    private void MoveHere(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } folder) _vm?.Shelf.Copy(folder, move: true);
    }

    private void OpenFile(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } path) ShelfService.Open(path);
    }

    private void ShowFile(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } path) ShelfService.ShowInExplorer(path);
    }

    private void RemoveFile(object sender, RoutedEventArgs e)
    {
        if (MenuTarget(sender) is { } path) _vm?.Shelf.Remove(path);
    }

    private void LoadIcon(object sender, RoutedEventArgs e)
    {
        if (sender is Image { DataContext: string path } image) image.Source = FileIcons.Get(path);
    }

    // Drag a file out of the drop zone into any app; double-click opens it.
    private void FileMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement { Tag: string path })
        {
            ShelfService.Open(path);
            return;
        }
        _dragStart = e.GetPosition(this);
    }

    private void FileMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement { Tag: string path }) return;
        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        var data = new DataObject(DataFormats.FileDrop, new[] { path });
        DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Move);
    }

    /// <summary>Opens the Windows share sheet (Nearby Sharing, Mail, Teams, and other apps).</summary>
    private void Share(object sender, RoutedEventArgs e)
    {
        if (_vm is null || _vm.Shelf.Items.Count == 0 || Window.GetWindow(this) is not IslandWindow window) return;
        try
        {
            window.EnableKeyboard();
            var hwnd = Native.Handle(window);
            var interop = DataTransferManager.As<IDataTransferManagerInterop>();
            var manager = MarshalInterface<DataTransferManager>.FromAbi(interop.GetForWindow(hwnd, DataTransferManagerIid));
            var files = _vm.Shelf.Items.ToList();
            manager.DataRequested += async (_, args) =>
            {
                var deferral = args.Request.GetDeferral();
                try
                {
                    var items = new List<global::Windows.Storage.IStorageItem>();
                    foreach (var file in files.Where(File.Exists))
                        items.Add(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(file));
                    args.Request.Data.Properties.Title = files.Count == 1 ? Path.GetFileName(files[0]) : $"{files.Count} files";
                    args.Request.Data.SetStorageItems(items);
                }
                finally
                {
                    deferral.Complete();
                }
            };
            interop.ShowShareUIForWindow(hwnd);
        }
        catch (Exception)
        {
            _vm.Shelf.CopyToClipboard();
        }
    }

    private static readonly Guid DataTransferManagerIid = new(0xa5caee9b, 0x8708, 0x49d1, 0x8d, 0x36, 0x67, 0xd2, 0x5a, 0x8d, 0xa0, 0x0c);

    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }
}

/// <summary>Shows a path's file name.</summary>
public sealed class FileNameConverter : IValueConverter
{
    public static readonly FileNameConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string path ? Path.GetFileName(path.TrimEnd('\\')) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>The icon Windows shows for a file or folder.</summary>
public static class FileIcons
{
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string path)
    {
        var key = Directory.Exists(path) ? "<folder>" : Path.GetExtension(path) is { Length: > 0 } ext && ext != ".exe" && ext != ".lnk" ? ext : path;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        try
        {
            ImageSource? source = null;
            if (Directory.Exists(path))
            {
                var info = new SHFILEINFO();
                if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), 0x100 /* SHGFI_ICON */) != IntPtr.Zero && info.hIcon != IntPtr.Zero)
                {
                    source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    DestroyIcon(info.hIcon);
                }
            }
            else
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                    source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            if (source is null) return null;
            source.Freeze();
            Cache[key] = source;
            return source;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
