using System.Windows.Controls;
using System.Windows.Media;
using ServiceLib.Handler.SysProxy;
using System.Windows.Shapes;
using Path = System.IO.Path;
using Point = System.Windows.Point;

namespace v2rayN.Views;

public partial class LinkShell : UserControl
{
    private MainWindow _host = null!;
    private MainWindowViewModel _vm = null!;
    private ProfilesViewModel Profiles => _vm.ProfilesViewModel;
    private StatusBarViewModel Bar => _vm.StatusBarViewModel;
    private static Config Cfg => ConfigTextHandler.Config;
    private readonly DispatcherTimer _filter = new() { Interval = TimeSpan.FromMilliseconds(310) };
    private readonly DispatcherTimer _time = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _uptime = new();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Queue<long> _download = new(), _upload = new();
    private readonly Queue<string> _logs = new();
    private string? _active;
    private bool _attached, _checking, _command, _stopped;
    private long _lastStat;

    public static readonly DependencyProperty OnlineProperty =
        DependencyProperty.Register(nameof(Online), typeof(bool), typeof(LinkShell), new PropertyMetadata(false));
    public bool Online { get => (bool)GetValue(OnlineProperty); private set => SetValue(OnlineProperty, value); }

    public LinkShell()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ArrangePage();
        _filter.Tick += async (_, _) => { _filter.Stop(); await ApplyFilter(); };
        _time.Tick += async (_, _) => await Tick();
    }

    internal void Attach(MainWindow owner, MainWindowViewModel vm)
    {
        if (_attached) return;
        _host = owner;
        _vm = vm;
        _attached = true;
        BindDialogs();
        DataContext = vm;
        void UpdateWindowState()
        {
            bool big = _host.WindowState == WindowState.Maximized;
            Maximize.Content = big ? "\uE923" : "\uE922";
            Maximize.ToolTip = big ? "还原" : "最大化";
            _host.BorderThickness = big ? new Thickness(7) : new Thickness(0);
        }
        _host.StateChanged += (_,_) => UpdateWindowState();
        UpdateWindowState();
        _host.Closed += (_, _) => {
            _time.Stop(); _filter.Stop();
            foreach (var sub in _subscriptions) sub.Dispose();
        };
        Profiles.ProfileItems.CollectionChanged += (_, _) => Dispatcher.InvokeAsync(RefreshRows);
        _subscriptions.Add(AppEvents.DispatcherStatisticsRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler).Subscribe(OnSpeed));
        _subscriptions.Add(AppEvents.SendMsgViewRequested.AsObservable()
            .ObserveOn(RxSchedulers.MainThreadScheduler).Subscribe(line => {
                if (string.IsNullOrEmpty(line)) return;
                _logs.Enqueue(line.TrimEnd());
                while (_logs.Count > 500) _logs.Dequeue();
            }));
        _host.PreviewKeyDown += (_,e) => {
            if (Visibility != Visibility.Visible) return;
            if (e.Key == Key.Escape && Keyboard.FocusedElement is not TextBox) Profiles.ServerSpeedtestStop();
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            { Search.Focus(); Search.SelectAll(); e.Handled = true; }
        };
        RefreshRows();
        ArrangePage();
        _time.Start();
        _ = Tick();
    }

    private void ArrangePage()
    {
        bool narrow = ActualWidth < 1040;
        Restart.Content = narrow ? null : "重启服务";
        Prefs.Content = ActualWidth < 960 ? null : "设置";
        Subscriptions.Margin = narrow ? new Thickness(0) : new Thickness(8,0,8,0);
        SearchBox.Width = narrow ? 146 : Math.Min(244, ActualWidth * .177);
        Banner.Height = Math.Clamp(Math.Min(ActualWidth / 8.6, ActualHeight / 6.1),110,158);
        Nodes.RowHeight = Math.Clamp(Math.Floor((ActualHeight - Banner.Height - 303) / 8), 38, 54);
        ServerBox.Width = narrow ? 174 : Math.Min(275, ActualWidth * .174);
        Current.MaxWidth = Math.Max(108, ServerBox.Width - 59);
        DownSlot.Margin = UpSlot.Margin = new Thickness(narrow ? 20 : 38,0,0,0);
        DownSlot.Width = UpSlot.Width = narrow ? 102 : 114;
    }

    private void BannerSizeChanged(object sender,SizeChangedEventArgs e) =>
        Banner.Clip = new RectangleGeometry(new Rect(0,0,e.NewSize.Width,e.NewSize.Height + 15),14,14);

    private void RefreshRows()
    {
        if (!_attached) return;
        bool blank = Profiles.ProfileItems.Count == 0;
        Empty.Visibility = blank ? Visibility.Visible : Visibility.Collapsed;
        bool filtered = Search.Text.Trim().Length != 0 || !string.IsNullOrEmpty(Profiles.SelectedSub?.Id);
        EmptyTitle.Text = filtered ? "没有匹配的节点" : "还没有节点";
        EmptyText.Text = filtered ? "更换分组或清除筛选，查看其他节点。" : "从剪贴板导入节点链接，或在订阅分组中添加订阅。";
        Import.Content = filtered ? "查看全部节点" : "从剪贴板导入";
        Speed.IsEnabled = !blank;
        var selected = Profiles.ProfileItems.FirstOrDefault(p => p.IsActive);
        if (selected != null) ShowCurrent(selected.Remarks);
        _active = null;
    }

    private void ShowCurrent(string? name)
    {
        Current.Text = string.IsNullOrWhiteSpace(name) ? "添加或导入节点" : name;
        Current.ToolTip = Current.Text;
        Country.Source = LinkValue.Flag(name);
    }

    // Identify only a core belonging to this portable application. A different
    // v2rayN installation listening on the same port must never light the badge.
    private static bool HasOwnCore(ECoreType type,string bin)
    {
        if (type == 0) return false;
        foreach (string exe in CoreInfoManager.Instance.GetCoreInfo(type)?.CoreExes ?? [])
        {
            foreach (var child in Process.GetProcessesByName(exe))
            {
                using (child)
                {
                    try
                    {
                        if (!child.HasExited && child.MainModule?.FileName is string path &&
                            path.StartsWith(bin, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException) { }
                }
            }
        }
        return false;
    }

    private async Task Tick()
    {
        if (!_attached || _checking || !_host.IsVisible || _host.WindowState == WindowState.Minimized) return;
        _checking = true;
        try
        {
            var config = Cfg;
            var key = config.IndexId ?? "";
            if (_active != key)
            {
                _active = key;
                var item = await ConfigTextHandler.GetDefaultServer();
                if (key == _active) ShowCurrent(item?.Remarks);
            }
            var type = AppManager.Instance.RunningCoreType;
            var bin = Path.GetFullPath(Path.Combine(Utils.StartupPath(),"bin")) + Path.DirectorySeparatorChar;
            bool running = await Task.Run(() => HasOwnCore(type,bin));
            if (!_command && _vm.BlReloadEnabled)
            {
                if (Online != running)
                {
                    SetOnline(running);
                    if (running) _stopped = false;
                }
            }
            bool busy = _command || !_vm.BlReloadEnabled;
            Power.IsEnabled = Restart.IsEnabled = !busy;
            Power.ToolTip = Online ? "断开当前连接" : "连接所选节点";
            Status.Text = busy ? "切换中" : Online ? "已连接" : "未连接";
            TimerText.Text = _uptime.Elapsed.ToString(@"hh\:mm\:ss");
            var mode = (ESysProxyType)Bar.SystemProxySelected;
            Proxy.IsChecked = !_stopped && mode is ESysProxyType.ForcedChange or ESysProxyType.Pac;
            SystemLabel.Text = "系统代理";
            ProxyMode.Content = ProxyModeName(mode) + "  ▾";
            LocalPort.Content = "本地端口  " + ConfigTextHandler.GetLocalPort();
            Lan.Content = config.Inbound.FirstOrDefault()?.AllowLANConn == true ? "局域网已开启" : "局域网已关闭";
            ServiceText.Text = busy ? "正在加载" : Online ? "服务运行中" : "服务未启动";
            LiveConnections.Content = _vm.ShowClashUI ? "当前连接  ›" : "连接信息  ›";
            if (!Online || Environment.TickCount64 - _lastStat > 5500)
            {
                bool statistics = config.GuiItem.EnableStatistics || config.GuiItem.DisplayRealTimeSpeed;
                UpdatePlots(0,0,Online && !statistics);
                DownSlot.ToolTip = UpSlot.ToolTip = !statistics ? "可在设置中开启实时速度或流量统计" : "来自内核的实时统计";
            }
        }
        catch (Exception e) { Logging.SaveLog("GPT_Link display",e); }
        finally { _checking = false; }
    }

    private void SetOnline(bool running)
    {
        Online = running;
        if (running) _uptime.Restart();
        else { _uptime.Reset(); _download.Clear(); _upload.Clear(); _lastStat = 0; }
        Light.Fill = ServiceDot.Fill = running ? new SolidColorBrush(Color.FromRgb(20,185,129)) : Brushes.LightSlateGray;
    }

    private void OnSpeed(ServerSpeedItem sample)
    {
        if (!Online || !IsVisible) return;
        _lastStat = Environment.TickCount64;
        UpdatePlots(sample.ProxyDown, sample.ProxyUp, false);
    }

    private void UpdatePlots(long incoming,long outgoing,bool missing)
    {
        void Draw(long value, Queue<long> data, TextBlock label, TextBlock unit, Polyline line, double width)
        {
            value = Math.Max(0,value);
            data.Enqueue(value);
            while (data.Count > 36) data.Dequeue();
            var factor = value >= 1048576 || value == 0 ? 1048576d : 1024d;
            label.Text = missing ? "—" : (value / factor).ToString("0.00", CultureInfo.InvariantCulture);
            unit.Text = factor > 1024 ? "MB/s" : "KB/s";
            double max = Math.Max(1L, data.Max());
            int i = 36 - data.Count;
            var points = new PointCollection { new Point(0,22) };
            foreach (long y in data) points.Add(new Point(i++ * width / 35, 22 - y / max * 20));
            line.Points = points;
        }
        Draw(incoming, _download, Down, DownUnit, DownLine, DownSlot.Width);
        Draw(outgoing, _upload, Up, UpUnit, UpLine, UpSlot.Width);
    }

    private async Task Guard(Func<Task> operation)
    {
        try { await operation(); }
        catch (Exception ex) { Logging.SaveLog("GPT_Link command",ex); NoticeManager.Instance.Enqueue("操作未完成，请查看运行日志。"); }
    }

    private async Task RunSwitch(Func<Task> operation)
    {
        if (_command || !_vm.BlReloadEnabled) return;
        _command = true;
        Power.IsEnabled = Restart.IsEnabled = false;
        try { await Guard(operation); }
        finally { _command = false; await Tick(); }
    }

    private async void PowerClick(object sender,RoutedEventArgs e)
    {
        if (!Online && string.IsNullOrEmpty(Cfg.IndexId) && Profiles.ProfileItems.Count == 0)
        { AddClick(sender,e); return; }
        if (Online)
        {
            await RunSwitch(async () => {
                await SysProxyHandler.UpdateSysProxy(Cfg,true);
                await CoreManager.Instance.CoreStop();
                _stopped = true;
                SetOnline(false);
            });
        }
        else await RunSwitch(_vm.Reload);
    }

    private async void RestartClick(object sender,RoutedEventArgs e) => await RunSwitch(_vm.Reload);

    private void ProxyClick(object sender,RoutedEventArgs e)
    {
        if (Proxy.IsChecked == true && !Online)
        {
            Proxy.IsChecked = false;
            NoticeManager.Instance.Enqueue("请先连接节点，再开启系统代理。");
            return;
        }
        Bar.SystemProxySelected = (int)(Proxy.IsChecked == true ? ESysProxyType.ForcedChange : ESysProxyType.ForcedClear);
    }

    private void ProxyModes(object sender, MouseButtonEventArgs e)
    {
        OpenProxyModes((UIElement)sender);
        e.Handled = true;
    }

    private void ProxyModeClick(object sender, RoutedEventArgs e) => OpenProxyModes((UIElement)sender);

    private static string ProxyModeName(ESysProxyType mode) => mode switch
    {
        ESysProxyType.ForcedClear => "清除系统代理",
        ESysProxyType.ForcedChange => "自动配置系统代理",
        ESysProxyType.Unchanged => "不改变系统代理",
        ESysProxyType.Pac => "Pac 模式",
        _ => "系统代理"
    };

    private void OpenProxyModes(UIElement anchor)
    {
        var menu = Menu();
        ProxyMode.Content = ProxyModeName((ESysProxyType)Bar.SystemProxySelected) + "  ▴";
        foreach (var (label,mode) in new[] { ("清除系统代理",ESysProxyType.ForcedClear),("自动配置系统代理",ESysProxyType.ForcedChange),("不改变系统代理",ESysProxyType.Unchanged),("Pac 模式",ESysProxyType.Pac) })
        {
            var item = Add(menu,label,() =>
            {
                Bar.SystemProxySelected = (int)mode;
                ProxyMode.Content = ProxyModeName(mode) + "  ▾";
            });
            item.IsCheckable = true;
            item.IsChecked = Bar.SystemProxySelected == (int)mode;
        }
        Open(menu,anchor);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (Hint == null || ClearFilter == null) return;
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearFilter.Visibility = Search.Text.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        _filter.Stop();
        if (_attached) _filter.Start();
    }

    private async Task ApplyFilter()
    {
        if (!_attached) return;
        await Guard(async () => {
            Profiles.ServerFilter = Search.Text.Trim();
            if (Profiles.ServerFilter.Length > 0) await Profiles.RefreshServers();
        });
    }
    private async void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { _filter.Stop(); await ApplyFilter(); e.Handled = true; }
        if (e.Key == Key.Escape) { Search.Clear(); e.Handled = true; }
    }
    private void ClearClick(object sender,RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
    private void HomeClick(object sender,RoutedEventArgs e)
    {
        Search.Clear();
        if (Group.Items.Count > 0) Group.SelectedIndex = 0;
        Nodes.Focus();
    }
    private void EmptyClick(object sender,RoutedEventArgs e)
    {
        if (Search.Text.Trim().Length != 0 || !string.IsNullOrEmpty(Profiles.SelectedSub?.Id)) HomeClick(sender,e);
        else _ = Guard(_host.AddServerViaClipboardAsync);
    }

    private void DragWindow(object sender,MouseButtonEventArgs e)
    {
        if (_attached) _host.LinkDrag(sender,e);
    }
    private void MinClick(object sender,RoutedEventArgs e) => _host.WindowState = WindowState.Minimized;
    private void MaxClick(object sender,RoutedEventArgs e) => _host.ToggleSize();
    private void CloseClick(object sender,RoutedEventArgs e) => _host.ToTray();
}
