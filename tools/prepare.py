"""Compose the desktop views on top of an unmodified upstream Git tree."""
import argparse
import hashlib
import io
import json
import re
import shutil
import subprocess
import zipfile
from pathlib import Path
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / ".build"
REPO = "https://github.com/2dust/v2rayN.git"


def read(file):
    return file.read_text(encoding="utf-8-sig")


def replace(source, old, new):
    if source.count(old) != 1:
        raise ValueError("Upstream Windows view has changed. Review the integration point: " + old[:75])
    return source.replace(old, new)


def patch_view(windows):
    xaml = windows / "Views" / "MainWindow.xaml"
    code = windows / "Views" / "MainWindow.xaml.cs"
    desktop = windows / "v2rayN.Windows.csproj"
    ui = read(xaml)
    start = ui.rindex('<Menu Margin="0,1"', 0, ui.index('x:Name="menuPromotion"'))
    end = ui.index('<Menu Margin="0,1"', ui.index('x:Name="menuPromotion"'))
    if ui[start:end].count("<MenuItem\n") != 1:
        raise ValueError("Review upstream menu structure before building")
    ui = ui[:start] + ui[end:]
    ui = replace(ui, 'Title="v2rayN"', 'Title="GPT_Link V2ray" WindowStyle="None" MinHeight="612"')
    ui = replace(ui, 'MinWidth="800"', 'MinWidth="892"')
    ui = replace(ui, 'ResizeMode="CanResizeWithGrip"', 'ResizeMode="CanResize"')
    ui = replace(ui, '<Window.Resources>', '''<WindowChrome.WindowChrome>
        <WindowChrome CaptionHeight="0" CornerRadius="0" ResizeBorderThickness="6"
            GlassFrameThickness="0" UseAeroCaptionButtons="False"/>
    </WindowChrome.WindowChrome>
    <Window.Resources>''')
    snack = '<materialDesign:Snackbar x:Name="MainSnackbar" MessageQueue="{materialDesign:MessageQueue}" />'
    ui = replace(ui, snack, '')
    ui = replace(ui, '<DockPanel>', '''<DockPanel x:Name="AdvancedHost" Visibility="Collapsed">
                <Border DockPanel.Dock="Top" Background="#EFF6FF" Padding="14,5" MouseLeftButtonDown="LinkDrag">
                    <DockPanel>
                        <Button DockPanel.Dock="Left" Content="‹  返回 GPT_Link V2ray" Click="ShowHome"/>
                        <Button DockPanel.Dock="Right" Content="×" ToolTip="关闭到托盘" Click="MenuClose_Click"/>
                        <TextBlock Text="高级视图" VerticalAlignment="Center" HorizontalAlignment="Center" Foreground="#334663"/>
                    </DockPanel>
                </Border>''')
    ui = replace(ui, '\n            </DockPanel>', '''
            </DockPanel>
            <view:LinkShell x:Name="Home"/>
            ''' + snack)
    if "menuPromotion" in ui:
        raise RuntimeError("Unexpected extra promotion menu")
    ElementTree.fromstring(ui)
    xaml.write_text(ui, encoding="utf-8")
    cs = read(code)
    cs = replace(cs, '        menuPromotion.Click += MenuPromotion_Click;', '')
    start = cs.index('    private void MenuPromotion_Click')
    end = cs.index('    private void MenuSettingsSetUWP_Click', start)
    if cs[start:end].count('private void') != 1:
        raise RuntimeError("Unexpected desktop handler layout")
    cs = cs[:start] + cs[end:]
    old_title = next(line for line in cs.splitlines() if 'Title = $"{Utils.GetVersion()}' in line)
    cs = replace(cs, old_title, '        Title = "GPT_Link V2ray";')
    cs = replace(cs, '        base.OnLoaded(sender, e);', '''        base.OnLoaded(sender, e);
        Home.Attach(this, ViewModel!);''')
    cs = replace(cs, '        _checkUpdateView ??= new CheckUpdateView();',
                 '''        Home.ShowUpdates();
    }

    internal void ShowCoreUpdates()
    {
        _checkUpdateView ??= new CheckUpdateView();''')
    if 'Promotion' in cs:
        raise ValueError("Review additional promotion entry points")
    code.write_text(cs, encoding="utf-8")

    app = windows / "App.xaml.cs"
    cs = read(app)
    cs = replace(cs, '        if (!AppManager.Instance.InitApp())', '''        CoreAssets.Ensure();

        if (!AppManager.Instance.InitApp())''')
    cs = replace(cs, '        base.OnStartup(e);', '''        base.OnStartup(e);
        // The GPT_Link home page always displays live traffic.
        ConfigTextHandler.Config.GuiItem.DisplayRealTimeSpeed = true;''')
    app.write_text(cs, encoding="utf-8")

    # Desktop UI only. The original core updater still handles its own assets.
    checker = windows / "Views" / "CheckUpdateView.xaml.cs"
    cs = read(checker)
    cs = replace(cs, '            this.OneWayBind(ViewModel, vm => vm.CheckUpdateModels, v => v.lstCheckUpdates.ItemsSource).DisposeWith(disposables);',
                 '''            LinkCorePicker.Attach(ViewModel!, lstCheckUpdates).DisposeWith(disposables);''')
    checker.write_text(cs, encoding="utf-8")
    proj = replace(read(desktop), '<OutputType>WinExe</OutputType>', '''<OutputType>WinExe</OutputType>
        <Product>GPT_Link V2ray</Product>
        <AssemblyTitle>GPT_Link V2ray</AssemblyTitle>
        <Description>GPT_Link V2ray • Windows desktop based on 2dust/v2rayN</Description>''')
    proj = replace(proj, '</Project>', '''    <ItemGroup>
        <Resource Include="Link\\Art\\*.png" />
        <EmbeddedResource Include="Link\\Bin\\**\\*" />
    </ItemGroup>
</Project>''')
    proj = replace(proj, '<AssemblyName>v2rayN</AssemblyName>', '<AssemblyName>GPT_Link V2ray</AssemblyName>')
    desktop.write_text(proj, encoding='utf-8')
    shutil.copyfile(ROOT / "overlay/Art/GPTLink.ico", windows / "Resources/v2rayN.ico")
    tray = windows / "Views" / "StatusBarView.xaml"
    tray.write_text(read(tray).replace('ToolTipText="v2rayN"', 'ToolTipText="GPT_Link V2ray"'), encoding="utf-8")


def prepare(source, lock, dest, test=False):
    sha = lock["commit"]
    if not re.fullmatch("[0-9a-f]{40}", sha) or not re.fullmatch(r"\d+\.\d+\.\d+", lock["tag"]):
        raise ValueError("Invalid version lock")
    if not isinstance(lock["revision"], int) or lock["revision"] < 1:
        raise ValueError("Invalid UI revision")
    if not source.is_dir():
        source.parent.mkdir(parents=True, exist_ok=True)
        subprocess.run(["git", "clone", "--no-checkout", "--depth=1", "--branch", lock["tag"], REPO, str(source)], check=True)
    def git(*args):
        return subprocess.check_output(["git", "-C", str(source), *args])
    if subprocess.run(["git", "-C", str(source), "cat-file", "-e", sha+"^{commit}"], stderr=subprocess.DEVNULL).returncode:
        git("fetch","--depth=1",REPO,sha)
    if git("rev-parse", sha+"^{commit}").decode().strip() != sha:
        raise RuntimeError("Unexpected source commit")
    if dest.exists():
        if dest.parent != BUILD or dest.name not in {"stage", "verify"} or dest.is_symlink() or dest.resolve() != dest:
            raise ValueError("Unsafe stage directory")
        shutil.rmtree(dest)
    dest.mkdir(parents=True)
    # git archive intentionally excludes local configuration, secrets and build caches.
    original = git("archive","--format=zip",sha,"v2rayN","LICENSE","global.json")
    with zipfile.ZipFile(io.BytesIO(original)) as archive:
        archive.extractall(dest)
    app = dest / "v2rayN"
    windows = app / "v2rayN.Windows"
    if f'<Version>{lock["tag"]}</Version>' not in read(app / "Directory.Build.props"):
        raise RuntimeError("Release number and upstream source version differ")
    patch_view(windows)
    project = windows / "v2rayN.Windows.csproj"
    project.write_text(replace(read(project), '<Product>GPT_Link V2ray</Product>',
        f'<Product>GPT_Link V2ray</Product>\n        <FileVersion>{lock["tag"]}.{lock["revision"]}</FileVersion>\n        <IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>'), encoding="utf-8")
    link = windows / "Link"
    shutil.copytree(ROOT / "overlay", link)
    stamp = f'{lock["tag"]}.{lock["revision"]}'
    (link / "BuildStamp.cs").write_text(
        'namespace v2rayN.Views;\ninternal static class LinkBuild {\n'
        f'    public const string Version = "{stamp}";\n'
        f'    public const string Upstream = "{lock["tag"]}";\n'
        f'    public const bool Preview = {str(lock["prerelease"]).lower()};\n'
        '}\n', encoding="utf-8")
    if test:
        # Inject the offline UI test runner into a separate, non-distributable tree.
        shutil.copyfile(ROOT / "tests/Smoke.cs", link / "Smoke.cs")
        target = windows / "App.xaml.cs"
        cs = replace(read(target), '        var exePathKey = Utils.GetMd5(Utils.GetExePath());',
                     '''        if (e.Args.Contains("--smoke")) { Smoke.Start(this); return; }
        var exePathKey = Utils.GetMd5(Utils.GetExePath());''')
        target.write_text(cs, encoding="utf-8")
    count = 0
    with zipfile.ZipFile(io.BytesIO(original)) as archive:
        for member in archive.namelist():
            if not member.endswith('/') and not member.startswith('v2rayN/v2rayN.Windows/'):
                if archive.read(member) != (dest / member).read_bytes():
                    raise ValueError(f"Non-UI change detected: {member}")
                count += 1
    print(f"Upstream {sha}. Verified {count} unchanged files outside the Windows application.")
    return windows / "v2rayN.Windows.csproj"


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--source",type=Path,default=BUILD/"source")
    p.add_argument("--test",action="store_true")
    args = p.parse_args()
    print(prepare(args.source.resolve(), json.loads(read(ROOT/"upstream.json")), BUILD/("verify" if args.test else "stage"),args.test))

