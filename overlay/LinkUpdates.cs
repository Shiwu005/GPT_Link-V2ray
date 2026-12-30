using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.RegularExpressions;

namespace v2rayN.Views;

internal sealed record LinkAsset(Version Version,Uri Download,string Sha256,long Size,bool Preview);

internal static class LinkReleases
{
    internal const string Repository="Shiwu005/GPT_Link-V2ray";
    internal const string Page="https://github.com/"+Repository;
    internal const string Name="GPT_Link V2ray.exe";
    private static readonly HttpClient Http=MakeClient();

    private static bool IsClientFile(string path)
    {
        var name=Path.GetFileName(path);
        return string.Equals(name,Name,StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(name,@"^GPT_Link-V2ray-v\d+\.\d+\.\d+\.\d+-win-x64\.exe$",RegexOptions.IgnoreCase);
    }

    private static HttpClient MakeClient()
    {
        var client=new HttpClient { Timeout=TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GPT-Link-V2ray/"+LinkBuild.Version);
        return client;
    }

    private static async Task<string> Releases(string repo,CancellationToken ct)
    {
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(24));
        return await Http.GetStringAsync("https://api.github.com/repos/"+repo+"/releases?per_page=16",cts.Token);
    }

    internal static LinkAsset? Pick(string json)
    {
        using var doc=JsonDocument.Parse(json);
        LinkAsset? best=null;
        foreach(var release in doc.RootElement.EnumerateArray())
        {
            if(release.GetProperty("draft").GetBoolean()) continue;
            var tag=release.GetProperty("tag_name").GetString();
            if(tag==null || !Regex.IsMatch(tag,@"^v\d+\.\d+\.\d+\.\d+$") ||
               !Version.TryParse(tag[1..],out var v) || (best!=null && best.Version >= v)) continue;
            var name="GPT_Link-V2ray-"+tag+"-win-x64.exe";
            var url=Page+"/releases/download/"+tag+"/"+name;
            foreach(var asset in release.GetProperty("assets").EnumerateArray())
            {
                if(asset.GetProperty("name").GetString()!=name || asset.GetProperty("browser_download_url").GetString()!=url)continue;
                if(!asset.TryGetProperty("digest",out var dg) || dg.GetString() is not string hash ||
                    !Regex.IsMatch(hash,@"^sha256:[0-9a-fA-F]{64}$"))continue;
                var bytes=asset.GetProperty("size").GetInt64();
                if(bytes<1 || bytes>512L*1024*1024)continue;
                best=new LinkAsset(v,new Uri(url),hash[7..],bytes,release.GetProperty("prerelease").GetBoolean());
            }
        }
        return best;
    }

    internal static async Task<LinkAsset?> Check(CancellationToken ct) => Pick(await Releases(Repository,ct));

    internal static async Task<(Version? Version,bool Preview)> Upstream(CancellationToken ct)
    {
        using var doc=JsonDocument.Parse(await Releases("2dust/v2rayN",ct));
        Version? current=null;
        bool pre=false;
        foreach(var release in doc.RootElement.EnumerateArray())
        {
            if(release.GetProperty("draft").GetBoolean())continue;
            var tag=release.GetProperty("tag_name").GetString()?.TrimStart('v');
            if(Version.TryParse(tag,out var n) && (current==null || n>current))
            {current=n;pre=release.GetProperty("prerelease").GetBoolean();}
        }
        return (current,pre);
    }

    internal static async Task<string> Download(LinkAsset item,IProgress<double> progress,CancellationToken ct)
    {
        var path=Path.Combine(AppContext.BaseDirectory,".gptlink-"+Guid.NewGuid().ToString("N")+".pending");
        try
        {
            using var response=await Http.GetAsync(item.Download,HttpCompletionOption.ResponseHeadersRead,ct);
            response.EnsureSuccessStatusCode();
            if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new InvalidDataException("HTTPS required");
            await using var stream=await response.Content.ReadAsStreamAsync(ct);
            await using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
            using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total=0;
            byte[] block=new byte[131072];
            int last=-1,n;
            while((n=await stream.ReadAsync(block,ct))>0)
            {
                total+=n;
                if(total>item.Size)throw new InvalidDataException("Incorrect file size");
                await file.WriteAsync(block.AsMemory(0,n),ct);
                sha.AppendData(block,0,n);
                int percent=(int)(total*100/item.Size);
                if(percent!=last){ progress.Report(percent);last=percent; }
            }
            if(total!=item.Size || !Convert.ToHexString(sha.GetHashAndReset()).Equals(item.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Checksum mismatch");
            await file.FlushAsync(ct);
            return path;
        }
        catch
        {
            if(File.Exists(path))File.Delete(path);
            throw;
        }
    }

    internal static string Install(string pending,LinkAsset asset)
    {
        var current=Environment.ProcessPath ?? throw new InvalidOperationException();
        if(!IsClientFile(current) ||
           !string.Equals(Path.GetDirectoryName(pending),Path.GetDirectoryName(current),StringComparison.OrdinalIgnoreCase) ||
           !pending.EndsWith(".pending",StringComparison.Ordinal) || asset.Version<=Version.Parse(LinkBuild.Version))
            throw new InvalidOperationException("Use the portable installation layout");
        using(var file=File.OpenRead(pending))
        {
            if(file.Length!=asset.Size || !Convert.ToHexString(SHA256.HashData(file)).Equals(asset.Sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Checksum mismatch");
        }
        var info=FileVersionInfo.GetVersionInfo(pending);
        if(info.ProductName!="GPT_Link V2ray" || !Version.TryParse(info.FileVersion,out var v) || v!=asset.Version)
            throw new InvalidDataException("Wrong product or version");
        string old=current+"."+LinkBuild.Version+"."+Guid.NewGuid().ToString("N")[..8]+".bak";
        File.Move(current,old);
        try { File.Move(pending,current); }
        catch { File.Move(old,current); throw; }
        return old;
    }
}

public partial class LinkShell
{
    internal void ShowUpdates()
    {
        var win=Sheet("检查更新",506,366);
        var panel=new StackPanel { Margin=new Thickness(23) };
        var first=Label("正在检查 GPT_Link 更新…",19,true);
        var local=Label($"当前客户端  {LinkBuild.Version}     ·     v2rayN  {LinkBuild.Upstream}"+(LinkBuild.Preview?"（预发布）":""));
        var upstream=Label("正在查询上游版本…");
        var hint=Label("仅安装来自 Shiwu005/GPT_Link-V2ray 的定制版本，保留现有界面、节点配置和内核。",13);
        var bar=new ProgressBar { Height=4, Minimum=0, Maximum=100, IsIndeterminate=true,
            Foreground=Brushes.DodgerBlue, Margin=new Thickness(0,5,0,18) };
        var actions=new WrapPanel { Margin=new Thickness(0,8,0,0) };
        var install=Secondary("下载更新",()=>{});
        var visit=Secondary("发布页面",()=>ProcUtils.ProcessStart(LinkReleases.Page+"/releases"));
        var cores=Secondary("内核与规则",()=>{win.Close(); _host.ShowCoreUpdates();});
        var done=Secondary("关闭",win.Close);
        install.Visibility=Visibility.Collapsed;
        foreach(var b in new[]{install,visit,cores,done})actions.Children.Add(b);
        foreach(var el in new UIElement[]{first,local,upstream,bar,hint,actions})panel.Children.Add(el);
        win.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        using var cts=new CancellationTokenSource();
        var ct=cts.Token;
        win.Closed+=(_,_)=>cts.Cancel();
        LinkAsset? latest=null;
        win.Loaded+=async (_,_)=>{
            var query=LinkReleases.Upstream(ct);
            try
            {
                latest=await LinkReleases.Check(ct);
                if(latest==null) first.Text="暂未找到可校验的定制版本";
                else if(latest.Version>Version.Parse(LinkBuild.Version))
                {
                    first.Text="发现 GPT_Link "+latest.Version+(latest.Preview?"（预发布）":"");
                    install.Visibility=Visibility.Visible;
                }
                else first.Text="GPT_Link 已是最新版本";
            }
            catch(Exception) { first.Text="暂时无法获取定制版本";hint.Text="请检查 GitHub 连接，或通过发布页面查看版本。"; }
            bar.IsIndeterminate=false;
            try
            {
                var result=await query;
                if(result.Version==null) upstream.Text="尚无上游版本信息";
                else
                {
                    upstream.Text="上游最新  "+result.Version+(result.Preview?"（预发布）":"");
                    var packaged=latest?.Version.ToString(3) ?? LinkBuild.Upstream;
                    if(result.Version>Version.Parse(packaged))
                        hint.Text="上游已有新版，正在等待适配。为保留你的界面，本客户端不会安装官方原版整包。";
                }
            }
            catch(Exception){upstream.Text="上游版本查询暂不可用";}
        };
        install.Click+=async (_,_)=>{
            if(latest==null)return;
            if(MessageBox.Show(win,$"将下载并校验 GPT_Link {latest.Version}"+(latest.Preview?"（预发布）":"")+"，仅替换本目录下的客户端程序。旧程序会保留为 .bak 文件，更新后请重新启动。是否继续？",
                "确认更新",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            install.IsEnabled=cores.IsEnabled=false;
            done.Content="取消";
            string? path=null;
            try
            {
                first.Text="正在下载更新…";
                hint.Text="关闭窗口可取消下载。";
                path=await LinkReleases.Download(latest,new Progress<double>(n=>bar.Value=n),ct);
                ct.ThrowIfCancellationRequested();
                var backup=LinkReleases.Install(path,latest);
                first.Text="客户端已更新";
                hint.Text="旧版本已备份为 "+Path.GetFileName(backup)+"。退出后请重新打开当前 GPT_Link V2ray 客户端。";
                install.Visibility=Visibility.Collapsed;
                done.Content="退出程序";
                done.Click+=(_,_)=>_ = Guard(()=>AppManager.Instance.AppExitAsync(true));
            }
            catch(OperationCanceledException) {first.Text="下载已取消或超时";done.Content="关闭";install.IsEnabled=cores.IsEnabled=true;}
            catch(Exception ex)
            {
                Logging.SaveLog("GPT_Link update",ex);
                first.Text="自动更新未完成";
                hint.Text="可从发布页面下载完整便携包。退出后解压到独立目录，保留原 guiConfigs。";
                done.Content="关闭"; install.IsEnabled=cores.IsEnabled=true;
            }
            finally { if(path!=null && File.Exists(path)) {try { File.Delete(path); } catch(IOException){} } }
        };
        win.ShowDialog();
    }
}
