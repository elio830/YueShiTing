from pathlib import Path
import hashlib, os, shutil, subprocess, tempfile, zipfile, re, io

ROOT = Path(__file__).resolve().parent
CACHE = ROOT / '.packages'
DIST = ROOT / 'dist'

def digest(data):
    return hashlib.sha256(data).hexdigest()

def package(name, version, expected):
    file = CACHE / f'{name}.{version}.nupkg'
    if not file.exists():
        url = f'https://api.nuget.org/v3-flatcontainer/{name}/{version}/{file.name}'
        print('Downloading', name, flush=True)
        # Retry interrupted NuGet transfers without caching a partial package.
        for attempt in range(3):
            try:
                data = subprocess.check_output(['curl.exe','--fail','--silent','--show-error',
                    '--location','--proto','=https','--connect-timeout','20','--max-time','180',url])
                break
            except subprocess.CalledProcessError:
                if attempt == 2:
                    raise
        if digest(data) != expected:
            raise ValueError(f'NuGet checksum mismatch: {name}')
        file.write_bytes(data)
    if digest(file.read_bytes()) != expected:
        raise ValueError(f'Invalid cache: {file}')
    return zipfile.ZipFile(file)

def compile_app(work):
    src = work / '源码'
    src.mkdir()
    for pattern in ['*.cs','build*.ps1','app.manifest','Journal.ico','Logo.png','海岸-日.jpg','海岸-夜.jpg','Theme.xaml','PhoneUpload.html','人物署名.tsv','参考译名.tsv','书目版本.tsv','原站阅读器/Reader.cs']:
        for file in (ROOT / '源码').glob(pattern):
            target = src / file.relative_to(ROOT / '源码')
            target.parent.mkdir(exist_ok=True)
            shutil.copyfile(file, target)
    tests = work / '测试'
    tests.mkdir()
    shutil.copyfile(ROOT / '测试/Checks.cs', tests / 'Checks.cs')
    with package('zxing.net','0.16.10','d27ace46197fe68b97607943aae6b76c4ca4a7a5ed28044b0f4ba61d33a70350') as z:
        (src / 'zxing.dll').write_bytes(z.read('lib/net48/zxing.dll'))
    viewer = work / '组件/原站阅读器'
    with package('microsoft.web.webview2','1.0.4370.26','1c0dacac84b70109b3fd42f90c53a0ba942abc3a87590d7a4e0ccd86e4a06cf4') as z:
        files = ['LICENSE.txt','NOTICE.txt','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll']
        files += [f'runtimes/win-{arch}/native/WebView2Loader.dll' for arch in ['x86','x64','arm64']]
        for name in files:
            path = viewer / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(z.read(('lib/net462/' if name.startswith('Microsoft.') else '') + name))
    for script, flags in [('build-reader.ps1',[]),('build.ps1',[]),('build.ps1',['-Test'])]:
        subprocess.run(['pwsh','-NoProfile','-File',src / script,*flags],cwd=work,check=True)
    subprocess.run([tests / 'Journal.Tests.exe',ROOT / 'docs/榜单导入示例.tsv'],cwd=work,check=True)

def archive(target, files):
    with zipfile.ZipFile(target,'w',zipfile.ZIP_DEFLATED,compresslevel=9) as z:
        for name, data in files.items():
            z.writestr(name, data)

def bundle(work):
    version = re.search(r'const string Version\s*=\s*"([0-9a-z.-]+)"', (ROOT/'源码/Settings.cs').read_text('utf-8-sig'))[1]
    kit = 'docs/AI协作指南.md docs/使用指南.md docs/更新与迁移.md docs/榜单导入示例.tsv images/home.png images/detail.png images/sites.png images/shelf.png'.split()
    docs = 'LICENSE.txt PRIVACY.md CHANGELOG.md SECURITY.md THIRD_PARTY_NOTICES.md ZXing.Net-LICENSE.txt docs/常见问题.md 使用说明.txt'.split()
    files = {n:(ROOT/n).read_bytes() for n in docs+kit}
    buf = io.BytesIO()
    archive(buf,{n:files[n] for n in kit})
    files['给AI的资料.zip'] = buf.getvalue()
    files['阅视听.exe'] = (work/'阅视听.exe').read_bytes()
    for f in sorted((work/'组件').rglob('*')):
        if f.is_file():
            files[f.relative_to(work).as_posix()] = f.read_bytes()
    files['文件校验.txt'] = ''.join(f'{digest(data)}  {n}\n' for n,data in files.items()).encode('utf-8-sig')
    out = DIST / f'YueShiTing-{version}-Windows.zip'
    archive(out,{'阅视听/'+n:b for n,b in files.items()})
    (DIST/'SHA256.txt').write_text(f'{digest(out.read_bytes())}  {out.name}\n',encoding='utf8')
    print(out)

if __name__ == '__main__':
    if os.name != 'nt':
        raise SystemExit('Build on Windows with PowerShell 7 and .NET Framework 4.8 targeting pack.')
    CACHE.mkdir(exist_ok=True)
    DIST.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=DIST) as folder:
        compile_app(Path(folder))
        bundle(Path(folder))
