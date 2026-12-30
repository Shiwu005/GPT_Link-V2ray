using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Documents;
using MaterialDesignThemes.Wpf;

namespace v2rayN.Views;

public partial class LinkShell
{
    private void BindDialogs()
    {
        _subscriptions.Add(Profiles.DispatcherRefreshServersBizInteraction.RegisterHandler(ctx=>{
            Dispatcher.InvokeAsync(RefreshRows);
            ctx.SetOutput(RxVoid.Default);
        }));
        _subscriptions.Add(Profiles.ProfilesFocusInteraction.RegisterHandler(ctx=>{
            if(IsVisible) Nodes.Focus();
            ctx.SetOutput(RxVoid.Default);
        }));
        _subscriptions.Add(Profiles.SetClipboardDataInteraction.RegisterHandler(ctx=>{
            WindowsUtils.SetClipboardData(ctx.Input);
            ctx.SetOutput(RxVoid.Default);
        }));
        _subscriptions.Add(Profiles.ShowYesNoInteraction.RegisterHandler(ctx=>{
            ctx.SetOutput(UI.ShowYesNo(ctx.Input)==MessageBoxResult.Yes);
        }));
        _subscriptions.Add(Profiles.ShareServerInteraction.RegisterHandler(async ctx=>{
            if(!string.IsNullOrEmpty(ctx.Input))
            {
                var dialog=new QrcodeView {imgQrcode={Source=QRCodeWindowsUtils.GetQRCode(ctx.Input)},txtContent={Text=ctx.Input}};
                await DialogHost.Show(dialog,"RootDialog");
            }
            ctx.SetOutput(RxVoid.Default);
        }));
    }
    private ContextMenu Menu() => new() { MinWidth=166, Placement=PlacementMode.Bottom, FontSize=14 };
    private static MenuItem Add(ContextMenu menu,string title,Action action)
    {
        var item = new MenuItem { Header=title, Height=34 };
        item.Click += (_,_) => action();
        menu.Items.Add(item);
        return item;
    }
    private static void Open(ContextMenu menu, UIElement anchor)
    {
        menu.PlacementTarget=anchor;
        menu.IsOpen=true;
    }
    private void Run(ICommand cmd)
    {
        if (cmd.CanExecute(null)) cmd.Execute(null);
        else NoticeManager.Instance.Enqueue("暂时无法执行该操作。");
    }
    private void AddClick(object sender,RoutedEventArgs e)
    {
        var menu=Menu();
        Add(menu,"从剪贴板导入    Ctrl+V",() => _ = Guard(_host.AddServerViaClipboardAsync));
        Add(menu,"扫描屏幕二维码    Ctrl+S",() => Run(_vm.AddServerViaScanCmd));
        Add(menu,"从图片导入",() => Run(_vm.AddServerViaImageCmd));
        menu.Items.Add(new Separator());
        foreach (var (label,command) in new (string,ICommand)[]{
            ("VLESS",_vm.AddVlessServerCmd),("VMess",_vm.AddVmessServerCmd),
            ("Trojan",_vm.AddTrojanServerCmd),("Shadowsocks",_vm.AddShadowsocksServerCmd),
            ("Hysteria 2",_vm.AddHysteria2ServerCmd),("SOCKS",_vm.AddSocksServerCmd),("HTTP",_vm.AddHttpServerCmd) })
            Add(menu,label,() => Run(command));
        Add(menu,"更多协议与高级功能…",() => _host.ShowAdvanced());
        Open(menu,(UIElement)sender);
    }

    private void SubscriptionClick(object sender,RoutedEventArgs e)
    {
        var menu=Menu();
        Add(menu,"管理订阅分组…",() => Run(_vm.SubSettingCmd));
        Add(menu,"新增订阅…",() => Run(Profiles.AddSubCmd));
        menu.Items.Add(new Separator());
        Add(menu,"更新全部订阅",() => Run(_vm.SubUpdateCmd));
        Add(menu,"通过代理更新全部订阅",() => Run(_vm.SubUpdateViaProxyCmd));
        Add(menu,"仅更新当前分组",() => Run(_vm.SubGroupUpdateCmd)).IsEnabled = !string.IsNullOrEmpty(Profiles.SelectedSub?.Id);
        Add(menu,"订阅更新工作流…",_host.Workflow);
        Open(menu,Subscriptions);
    }
    private void SettingsClick(object sender,RoutedEventArgs e)
    {
        var menu=Menu();
        Add(menu,"参数设置…",() => Run(_vm.OptionSettingCmd));
        Add(menu,"路由设置…",() => Run(_vm.RoutingSettingCmd));
        Add(menu,"DNS 设置…",() => Run(_vm.DNSSettingCmd));
        Add(menu,"全局快捷键…",() => Run(_vm.GlobalHotkeySettingCmd));
        Add(menu,"备份与还原…",_host.Backup);
        Add(menu,"内核与规则更新…",_host.ShowCoreUpdates);
        menu.Items.Add(new Separator());
        Add(menu,"高级视图",() => _host.ShowAdvanced());
        Add(menu,"打开程序目录",() => Run(_vm.OpenTheFileLocationCmd));
        Add(menu,"以管理员身份重启",() => Run(_vm.RebootAsAdminCmd));
        menu.Items.Add(new Separator());
        Add(menu,"退出 GPT_Link V2ray",() => _ = Guard(() => AppManager.Instance.AppExitAsync(true)));
        Open(menu,Prefs);
    }
    private void SubManage(object sender,RoutedEventArgs e) => Run(_vm.SubSettingCmd);
    private void OptionsClick(object sender,RoutedEventArgs e) => Run(_vm.OptionSettingCmd);
    private void UpdateClick(object sender,RoutedEventArgs e) => ShowUpdates();
    private void DeploymentClick(object sender,RoutedEventArgs e) => ShowDeployment();
    private async void SpeedClick(object sender,RoutedEventArgs e)
    {
        await Guard(()=> Profiles.ServerSpeedtest(ESpeedActionType.Mixedtest));
    }

    private void CurrentClick(object sender,RoutedEventArgs e)
    {
        HomeClick(sender,e);
        var active=Profiles.ProfileItems.FirstOrDefault(p=>p.IsActive);
        if (active != null) { Pick(active); Nodes.ScrollIntoView(active); }
        else if (string.IsNullOrWhiteSpace(Cfg.IndexId)) AddClick(sender,e);
    }

    private void RowsChanged(object sender,SelectionChangedEventArgs e)
    {
        if (!_attached || Nodes.SelectedItem is not ProfileItemModel row) return;
        Profiles.SelectedProfile = row;
        Profiles.SelectedProfiles = Nodes.SelectedItems.OfType<ProfileItemModel>().ToList();
    }
    private void Pick(ProfileItemModel row)
    {
        Nodes.SelectedItem=row;
        Profiles.SelectedProfile=row;
        Profiles.SelectedProfiles=[row];
    }
    private static T? FindParent<T>(DependencyObject? node) where T:DependencyObject
    {
        while (node is not null && node is not T)
            node=node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        return node as T;
    }

    private Task Select(ProfileItemModel row)
    {
        Pick(row);
        if (row.IndexId == Cfg.IndexId)
            return Online ? Task.CompletedTask : RunSwitch(_vm.Reload);
        return RunSwitch(() => Profiles.SetDefaultServer(row.IndexId));
    }
    private async void ConnectClick(object sender,RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ProfileItemModel row) await Select(row);
    }
    private async void RowDoubleClick(object sender,MouseButtonEventArgs e)
    {
        var target=e.OriginalSource as DependencyObject;
        if (FindParent<Button>(target) != null || FindParent<DataGridRow>(target)?.Item is not ProfileItemModel row) return;
        e.Handled=true;
        Pick(row);
        if (Cfg.UiItem.DoubleClick2Activate) await Select(row);
        else await Guard(Profiles.EditServerAsync);
    }
    private async void NodeKeys(object sender,KeyEventArgs e)
    {
        if (Nodes.SelectedItem is not ProfileItemModel row) return;
        if (e.Key == Key.Enter) {e.Handled=true; await Select(row);}
        if (e.Key == Key.Delete) {e.Handled=true; await Guard(Profiles.RemoveServerAsync);}
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        { e.Handled=true; await Guard(()=>Profiles.Export2ShareUrlAsync(false)); }
    }

    private void RowContext(object sender,MouseButtonEventArgs e)
    {
        if (FindParent<DataGridRow>(e.OriginalSource as DependencyObject)?.Item is not ProfileItemModel row) return;
        e.Handled=true;
        NodeMenu(row,Nodes,true);
    }
    private void RowMenu(object sender,RoutedEventArgs e)
    {
        if (sender is Button {DataContext:ProfileItemModel row} b) NodeMenu(row,b,false);
    }
    private void NodeMenu(ProfileItemModel row,UIElement element,bool mouse)
    {
        Pick(row);
        var m=Menu();
        Add(m,"查看及编辑节点…",() => _ = Guard(Profiles.EditServerAsync));
        Add(m,"连接此节点",() => _ = Select(row));
        Add(m,"测试延迟",() => _ = Guard(()=>Profiles.ServerSpeedtest(ESpeedActionType.Realping)));
        Add(m,"测试速度",() => _ = Guard(()=>Profiles.ServerSpeedtest(ESpeedActionType.Speedtest)));
        Add(m,"停止测试    Esc",Profiles.ServerSpeedtestStop);
        m.Items.Add(new Separator());
        Add(m,"分享二维码",() => _ = Guard(Profiles.ShareServerAsync));
        Add(m,"复制分享链接",() => _ = Guard(()=>Profiles.Export2ShareUrlAsync(false)));
        Add(m,"复制节点",() => Run(Profiles.CopyServerCmd));
        Add(m,"删除节点…",() => _ = Guard(Profiles.RemoveServerAsync));
        if (mouse) m.Placement=PlacementMode.MousePoint;
        Open(m,element);
    }
    private Window Sheet(string title,double w=422,double h=335)
    {
        var sheet=new Window { Title=title+" · GPT_Link V2ray", Background=Brushes.White,
            Width=w,Height=h, MinWidth=Math.Min(366,w),MinHeight=Math.Min(270,h),Owner=_host,
            ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            FontSize=14,FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI"),Foreground=Brushes.MidnightBlue };
        sheet.PreviewKeyDown+=(_,e)=>{ if(e.Key==Key.Escape) {e.Handled=true;sheet.Close();} };
        return sheet;
    }
    private Button Secondary(string text,Action action)
    {
        var b=new Button {Style=(Style)FindResource("Outline"), Content=text, Margin=new Thickness(0,0,8,0)};
        b.Click+=(_,_)=>action();
        return b;
    }
    private static TextBlock Label(string text,int size=14,bool bold=false) =>
        new() { Text=text, FontSize=size, TextWrapping=TextWrapping.Wrap,
            Foreground=new SolidColorBrush(bold ? Color.FromRgb(23,34,56) : Color.FromRgb(72,86,111)),
            FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal, Margin=new Thickness(0,0,0,10) };

    private void AboutClick(object sender,RoutedEventArgs e)
    {
        var win=Sheet("关于",460,327);
        var panel=new StackPanel {Margin=new Thickness(24)};
        panel.Children.Add(Label("GPT_Link V2ray",23,true));
        panel.Children.Add(Label($"版本 {LinkBuild.Version}  ·  Windows x64"));
        panel.Children.Add(Label($"基于 2dust/v2rayN {LinkBuild.Upstream}"+(LinkBuild.Preview?"（预发布版）":"")+" · GPL-3.0"));
        panel.Children.Add(Label("本项目独立维护 Windows 界面，与 OpenAI 无隶属关系。网络连接、订阅、路由和测速使用 v2rayN 原有逻辑。关闭窗口会保留托盘服务。"));
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,5,0,0)};
        buttons.Children.Add(Secondary("项目主页",()=>ProcUtils.ProcessStart(LinkReleases.Page)));
        buttons.Children.Add(Secondary("上游项目",()=>ProcUtils.ProcessStart("https://github.com/2dust/v2rayN")));
        buttons.Children.Add(Secondary("关闭",win.Close));
        panel.Children.Add(buttons);
        win.Content=new ScrollViewer {Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        win.ShowDialog();
    }

    private void ConnectionsClick(object sender,RoutedEventArgs e)
    {
        if (_vm.ShowClashUI) { _host.ShowAdvanced(2); return; }
        var win=Sheet("连接信息",450,292);
        var panel=new StackPanel {Margin=new Thickness(24)};
        panel.Children.Add(Label(Status.Text,20,true));
        panel.Children.Add(Label(Bar.RunningServerDisplay??Current.Text));
        panel.Children.Add(Label(Bar.RunningInfoDisplay??""));
        panel.Children.Add(Label("当前内核不提供 Clash 连接列表。"));
        panel.Children.Add(Secondary("关闭",win.Close));
        win.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        win.ShowDialog();
    }

    private void LogsClick(object sender,RoutedEventArgs e)
    {
        var win=Sheet("运行日志",Math.Min(890,_host.ActualWidth-54),Math.Min(572,_host.ActualHeight-40));
        var panel=new DockPanel{Margin=new Thickness(18)};
        var tools=new DockPanel{Margin=new Thickness(0,0,0,10)};
        var filter=new TextBox{Style=null,Padding=new Thickness(8),VerticalContentAlignment=VerticalAlignment.Center,
            Background=Brushes.White,Foreground=Brushes.MidnightBlue,ToolTip="按关键字筛选日志"};
        var output=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Style=null,
            FontFamily=new FontFamily("Consolas,Microsoft YaHei UI"), Background=Brushes.WhiteSmoke,Foreground=Brushes.DarkSlateGray,
            FontSize=13,Padding=new Thickness(12),BorderThickness=new Thickness(0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        void Refresh()
        {
            var s=string.Join(Environment.NewLine,_logs.Where(x=>x.Contains(filter.Text,StringComparison.OrdinalIgnoreCase)));
            if(output.Text!=s) { output.Text=s; output.ScrollToEnd(); }
        }
        tools.Children.Add(Secondary("清空",()=>{_logs.Clear();Refresh();}));
        tools.Children.Add(Secondary("复制",()=>{ if(output.Text.Length>0) WindowsUtils.SetClipboardData(output.Text); }));
        tools.Children.Add(new TextBlock{Text="筛选",Foreground=Brushes.SlateGray,VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(4,0,8,0)});
        tools.Children.Add(filter);
        DockPanel.SetDock(tools,Dock.Top);
        panel.Children.Add(tools);
        panel.Children.Add(output);
        filter.TextChanged+=(_,_)=>Refresh();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>Refresh();
        win.Content=panel;
        Refresh(); timer.Start();
        try { win.ShowDialog(); } finally { timer.Stop(); }
    }
}
