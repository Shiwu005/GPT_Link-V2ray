using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Controls;

namespace v2rayN.Views;

internal sealed class LinkDeploymentSession : IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _panel;
    private string _csrf;
    private LinkDeploymentSession(HttpClient http, Uri panel, string csrf)
    {
        _http = http;
        _panel = panel;
        _csrf = csrf;
    }
    internal static async Task<LinkDeploymentSession> Login(string address, string username, string password, CancellationToken ct)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var input) || input.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("面板地址必须使用 HTTPS");
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            throw new InvalidOperationException("请输入用户名和密码");

        var panel = new Uri(input.GetLeftPart(UriPartial.Authority).TrimEnd('/') + "/");
        var cookies = new CookieContainer();
        var handler = new HttpClientHandler { CookieContainer = cookies, AllowAutoRedirect = false, UseProxy = true };
        if (WebRequest.DefaultWebProxy is { } proxy) handler.Proxy = proxy;
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GPT-Link-V2ray/" + LinkBuild.Version);
        http.DefaultRequestHeaders.TryAddWithoutValidation("ngrok-skip-browser-warning", "true");
        try
        {
            using var page = await http.GetAsync(panel, ct);
            if (!page.IsSuccessStatusCode) throw new InvalidOperationException("面板地址无法访问");
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(panel, "login"))
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["user"] = username.Trim(),
                    ["password"] = password
                })
            };
            request.Headers.TryAddWithoutValidation("Origin", panel.GetLeftPart(UriPartial.Authority).TrimEnd('/'));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is not (HttpStatusCode.SeeOther or HttpStatusCode.Found or HttpStatusCode.Moved))
                throw new InvalidOperationException(response.StatusCode == HttpStatusCode.Unauthorized ? "用户名或密码错误" : "登录验证失败");
            using var dashboard = await http.GetAsync(panel, ct);
            var html = await dashboard.Content.ReadAsStringAsync(ct);
            var csrf = ReadHidden(html, "csrf");
            if (!dashboard.IsSuccessStatusCode || string.IsNullOrEmpty(csrf) || !html.Contains("个人订阅", StringComparison.Ordinal))
                throw new InvalidOperationException("登录未成功，请检查账号、密码和面板地址");
            return new LinkDeploymentSession(http, panel, csrf);
        }
        catch
        {
            http.Dispose();
            throw;
        }
    }

    private static string? ReadHidden(string html, string name)
    {
        return ReadInputValue(html, "name", name);
    }

    private static string? ReadInputValue(string html, string attribute, string expected)
    {
        var pattern = "<input\\b(?=[^>]*\\b" + Regex.Escape(attribute) + "=[\"']" + Regex.Escape(expected)
            + "[\"'])(?=[^>]*\\bvalue=[\"']([^\"']+)[\"'])[^>]*>";
        var match = Regex.Match(html, pattern, RegexOptions.IgnoreCase);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : null;
    }

    internal async Task<string> GetSubscriptionLink(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_panel, "action"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["csrf"] = _csrf,
                ["op"] = "open"
            })
        };
        request.Headers.TryAddWithoutValidation("Origin", _panel.GetLeftPart(UriPartial.Authority).TrimEnd('/'));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.SeeOther)
            throw new InvalidOperationException(response.StatusCode == HttpStatusCode.Forbidden ? "登录已过期，请重新登录" : "订阅链接获取失败");
        using var dashboard = await _http.GetAsync(_panel, ct);
        var html = await dashboard.Content.ReadAsStringAsync(ct);
        if (!dashboard.IsSuccessStatusCode)
            throw new InvalidOperationException("登录已过期，请重新登录");
        var csrf = ReadHidden(html, "csrf");
        if (!string.IsNullOrEmpty(csrf)) _csrf = csrf;
        var link = ReadInputValue(html, "id", "link");
        if (string.IsNullOrEmpty(link))
            throw new InvalidOperationException("订阅链接未生成，请稍后重试");
        return link;
    }

    public void Dispose() => _http.Dispose();
}

public partial class LinkShell
{
    private const string AutoSubscriptionRemark = "GPT-LINK PRO 临时订阅";
    private const string AutoSubscriptionMemo = "GPT_Link V2ray 自动获取";

    private async Task<int> ImportSubscriptionAsync(string url)
    {
        var uri = Utils.TryUri(url);
        if (uri is null || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("订阅链接必须使用 HTTPS");

        var items = await ConfigDbQuery.SubItems();
        var item = items.FirstOrDefault(x => string.Equals(x.Memo, AutoSubscriptionMemo, StringComparison.Ordinal))
            ?? items.FirstOrDefault(x => x.SubItemType == ESubItemType.Subscription &&
                string.Equals(x.Remarks, AutoSubscriptionRemark, StringComparison.Ordinal));
        item ??= new SubItem { Id = string.Empty };
        item.SubItemType = ESubItemType.Subscription;
        item.Remarks = AutoSubscriptionRemark;
        item.Memo = AutoSubscriptionMemo;
        item.Url = url;
        item.Enabled = true;
        if (await ConfigDbHandler.AddSubItem(item) != 0)
            throw new InvalidOperationException("订阅分组保存失败");

        await Profiles.RefreshSubscriptions();
        var selected = Profiles.SubItems.FirstOrDefault(x => x.Id == item.Id);
        if (selected is null)
            throw new InvalidOperationException("订阅分组刷新失败");
        Profiles.SelectedSub = selected;
        await _vm.UpdateSubscriptionProcess(selected.Id, false);
        return Profiles.ProfileItems.Count;
    }

    private void ShowDeployment()
    {
        var win = Sheet("获取订阅", 566, 570);
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(Label("登录 GPT-LINK PRO 后获取临时订阅链接。账号和密码只发送到你填写的 HTTPS 面板地址。", 13));
        var address = new TextBox { Text = "https://rise-hydrant-payable.ngrok-free.dev/", Height = 34, Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 9), ToolTip = "例如 https://你的面板域名/" };
        var user = new TextBox { Height = 34, Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 9), ToolTip = "面板用户名" };
        var password = new PasswordBox { Height = 34, Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 12), ToolTip = "面板密码" };
        var addressLabel = Label("面板地址", 12);
        var userLabel = Label("用户名", 12);
        var passwordLabel = Label("密码", 12);
        var account = Label("GPT-LINK PRO\n个人订阅", 19, true);
        account.Visibility = Visibility.Collapsed;
        var status = Label("尚未登录", 13);
        var login = Secondary("登录验证", () => { });
        var fetch = Secondary("获取订阅链接", () => { });
        var copy = Secondary("复制并加载", () => { });
        fetch.IsEnabled = copy.IsEnabled = false;
        copy.Visibility = Visibility.Collapsed;
        var close = Secondary("关闭", win.Close);
        panel.Children.Add(addressLabel); panel.Children.Add(address);
        panel.Children.Add(userLabel); panel.Children.Add(user);
        panel.Children.Add(passwordLabel); panel.Children.Add(password);
        panel.Children.Add(account);
        var link = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Height = 58, Padding = new Thickness(9), Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
        panel.Children.Add(link);
        var actions = new WrapPanel(); actions.Children.Add(login); actions.Children.Add(fetch); actions.Children.Add(copy); actions.Children.Add(close); panel.Children.Add(actions); panel.Children.Add(status);
        win.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        LinkDeploymentSession? session = null;
        var busy = false;
        login.Click += async (_, _) =>
        {
            if (busy) return; busy = true; login.IsEnabled = false; fetch.IsEnabled = copy.IsEnabled = false; link.Visibility = Visibility.Collapsed; copy.Visibility = Visibility.Collapsed;
            try
            {
                session?.Dispose();
                session = await LinkDeploymentSession.Login(address.Text, user.Text, password.Password, CancellationToken.None);
                addressLabel.Visibility = userLabel.Visibility = passwordLabel.Visibility = address.Visibility = user.Visibility = password.Visibility = Visibility.Collapsed;
                account.Visibility = Visibility.Visible;
                status.Text = "登录成功，可以获取临时订阅链接。"; fetch.IsEnabled = true;
            }
            catch (Exception ex) { status.Text = ex is HttpRequestException ? "面板连接失败，请检查地址和网络。" : ex.Message; }
            finally { busy = false; login.IsEnabled = true; }
        };
        fetch.Click += async (_, _) =>
        {
            if (session is null) return;
            fetch.IsEnabled = false;
            try { status.Text = "正在生成订阅链接…"; link.Text = await session.GetSubscriptionLink(CancellationToken.None); link.Visibility = copy.Visibility = Visibility.Visible; copy.IsEnabled = true; WindowsUtils.SetClipboardData(link.Text); status.Text = "订阅链接已生成并复制，60 秒内有效。"; }
            catch (Exception ex) { status.Text = ex is HttpRequestException ? "订阅链接获取失败，请检查面板地址和网络。" : ex.Message; }
            finally { fetch.IsEnabled = true; }
        };
        copy.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(link.Text)) return;
            copy.IsEnabled = false;
            WindowsUtils.SetClipboardData(link.Text);
            try
            {
                status.Text = "链接已复制，正在自动加载订阅…";
                var count = await ImportSubscriptionAsync(link.Text);
                status.Text = count > 0
                    ? $"订阅已加载，当前节点 {count} 个。"
                    : "订阅已加入分组，但暂未获取到节点，请稍后重试。";
            }
            catch (Exception ex)
            {
                Logging.SaveLog("GPT_Link subscription import", ex);
                status.Text = "链接已复制，但自动加载失败，请打开订阅分组重试。";
            }
            finally { copy.IsEnabled = true; }
        };
        win.Closed += (_, _) => session?.Dispose();
        win.ShowDialog();
    }
}
