using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.RegularExpressions;

namespace v2rayN.Views;

// Keep the original desktop view available for less common commands.
public partial class MainWindow
{
    internal void ShowAdvanced(int pane = -1)
    {
        Home.Visibility = Visibility.Collapsed;
        AdvancedHost.Visibility = Visibility.Visible;
        if (pane < 0) return;
        int offset = _config.UiItem.MainGirdOrientation == EGirdOrientation.Tab ? 1 : 0;
        ViewModel!.TabMainSelectedIndex = pane + offset;
    }

    private void ShowHome(object sender, RoutedEventArgs e)
    {
        AdvancedHost.Visibility = Visibility.Collapsed;
        Home.Visibility = Visibility.Visible;
    }

    internal void LinkDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.Handled) return;
        if (e.ClickCount == 2) { ToggleSize(); return; }
        if (e.LeftButton == MouseButtonState.Pressed && WindowState == WindowState.Normal)
            DragMove();
    }

    internal void ToggleSize() => WindowState = WindowState == WindowState.Maximized
        ? WindowState.Normal : WindowState.Maximized;

    internal void ToTray() => MenuClose_Click(this, new RoutedEventArgs());
    internal void Backup() => MenuBackupAndRestore_Click(this, new RoutedEventArgs());
    internal void Workflow() => MenuSubscriptionWorkflow_Click(this, new RoutedEventArgs());
}

// Guard the desktop choice only in the Windows presenter. The upstream installer
// must never receive the "v2rayN" target when the user updates cores or GeoFiles.
internal sealed class LinkCorePicker : IDisposable
{
    private readonly CheckUpdateViewModel _model;
    private readonly ItemsControl _items;
    private LinkCorePicker(CheckUpdateViewModel model, ItemsControl items)
    {
        _model = model;
        _items = items;
        Refresh();
        _model.CheckUpdateModels.CollectionChanged += Changed;
    }
    public static IDisposable Attach(CheckUpdateViewModel model, ItemsControl items)
        => new LinkCorePicker(model, items);
    private void Changed(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();
    private void Refresh()
    {
        foreach (var entry in _model.CheckUpdateModels.Where(m => m.CoreType == ECoreType.v2rayN))
            entry.IsSelected = false;
        _items.ItemsSource = _model.CheckUpdateModels.Where(m => m.CoreType != ECoreType.v2rayN).ToList();
    }
    public void Dispose() => _model.CheckUpdateModels.CollectionChanged -= Changed;
}

public sealed class LinkValue : IValueConverter
{
    private static readonly Dictionary<string, BitmapImage> Images = new();
    private static readonly (string Code, Regex Pattern)[] Areas =
    [
        ("us", new(@"美国|美國|🇺🇸|\b(?:US|USA|United States)\b|洛杉矶|西雅图|皮斯卡特维", RegexOptions.IgnoreCase)),
        ("jp", new(@"日本|东京|東京|大阪|🇯🇵|\b(?:JP|Japan|Tokyo)\b", RegexOptions.IgnoreCase)),
        ("hk", new(@"香港|🇭🇰|\b(?:HK|Hong ?Kong)\b", RegexOptions.IgnoreCase)),
        ("sg", new(@"新加坡|狮城|獅城|🇸🇬|\b(?:SG|Singapore)\b", RegexOptions.IgnoreCase)),
        ("gb", new(@"英国|英國|伦敦|倫敦|🇬🇧|\b(?:UK|GB|London)\b", RegexOptions.IgnoreCase)),
        ("de", new(@"德国|德國|法兰克福|🇩🇪|\b(?:DE|Germany|Frankfurt)\b", RegexOptions.IgnoreCase))
    ];

    internal static BitmapImage Flag(string? name)
    {
        string code = Areas.FirstOrDefault(it => it.Pattern.IsMatch(name ?? "")).Code ?? "Globe";
        if (!Images.TryGetValue(code, out var img))
        {
            img = new BitmapImage(new Uri("pack://application:,,,/Link/Art/" + code + ".png", UriKind.Absolute));
            img.Freeze();
            Images[code] = img;
        }
        return img;
    }
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var s = value?.ToString()?.Trim() ?? "";
        bool number = int.TryParse(s, out int delay);
        return (parameter as string) switch
        {
            "flag" => Flag(s),
            "route" => s switch { "V4-绕过大陆(Whitelist)" => "绕过大陆", "V4-全局(Global)" => "全局代理", "V4-黑名单(Blacklist)" => "黑名单", _ => s },
            "ping" => number ? (delay > 0 ? $"{delay} ms" : delay < 0 ? "超时" : "—") : s.Length == 0 ? "—" : s,
            "color" => !number || delay == 0 ? Brushes.SlateGray :
                       delay < 0 || delay >= 400 ? Brushes.IndianRed :
                       delay >= 200 ? Brushes.DarkGoldenrod : Brushes.SeaGreen,
            "bars" => !number || delay <= 0 ? "" :
                      delay >= 400 ? "\uE86D" : delay >= 200 ? "\uE86E" : delay >= 100 ? "\uE86F" : "\uE870",
            "speed" => decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ||
                       decimal.TryParse(s, out d) ? $"{d:0.00} MB/s" : s.Length == 0 ? "—" : s,
            _ => s
        };
    }
    public object ConvertBack(object value, Type t, object parameter, CultureInfo culture) => Binding.DoNothing;
}
