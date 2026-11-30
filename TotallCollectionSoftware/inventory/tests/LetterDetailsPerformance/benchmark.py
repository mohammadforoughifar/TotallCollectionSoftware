"""Native differential/performance probe; this does NOT measure browser/WASM latency.

Requires git, Python 3 and .NET 8. Uses the pre-fix sanitizer from git without
changing the working tree, and builds only two production helpers in a temp dir.
"""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

BASELINE = '8b7e81929647ea9c76da5a60f2cf90dbcbe2fbac'
ROOT = Path(__file__).resolve().parents[2]
REPO = ROOT.parents[1]
SANITIZER = ROOT / 'src/Inventory.Shared/Security/RichLetterHtml.cs'
CACHE = ROOT / 'src/Inventory.Client/Services/SanitizedLetterBody.cs'
DOTNET = shutil.which('dotnet') or str(Path(os.environ.get('DOTNET_ROOT', '')) / 'dotnet')
PROGRAM = r'''
using System.Diagnostics;
using Inventory.Shared.Security;
using Inventory.Client.Services;

var random = new Random(9417);
var names = new[]{"p","P","img","IMG","h1","p_bad","script","unknown","table","td","a","span","svg","input"};
var attributes = new[]{"", " src='data:image/png;base64,AAAA'", " src=javascript:bad() onerror='bad()'", " style='color:red; width:12px'", " title='x>y'", " src=x/", " dir=rtl", " colspan=2", " width='42%'", " junk\"quote='test'", "<b", " aria-label=x"};
var spaces = new[]{"", " ", "\t", "\r\n", "\u00a0"};
for (int i=0; i<10000; i++) {
    var html="prefix<"+spaces[random.Next(spaces.Length)]+(random.Next(4)==0?"/":"")+spaces[random.Next(spaces.Length)]+names[random.Next(names.Length)]+attributes[random.Next(attributes.Length)]+spaces[random.Next(spaces.Length)]+(random.Next(3)==0?"/":"")+">text";
    var before=LegacyRichLetterHtml.Sanitize(html); var after=RichLetterHtml.Sanitize(html);
    if(before!=after) throw new Exception("Sanitizer output changed at case "+i+": "+System.Text.Json.JsonSerializer.Serialize(new{html,before,after}));
}
Console.WriteLine("DIFFERENTIAL: 10,000 deterministic valid/malformed tag cases have byte-identical sanitized output.");

static (double ms, long bytes) Bench(Func<string> action) {
    var times = new List<double>(); long bytes = 0;
    for(int i=0;i<5;i++) {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew(); action(); times.Add(sw.Elapsed.TotalMilliseconds);
        bytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }
    return (times.Order().ElementAt(2), bytes/5);
}
foreach (var size in new[]{256*1024,1024*1024,4*1024*1024}) {
    var body="<p>نامه آزمایشی</p><img src=\"data:image/png;base64,"+new string('A',size)+"\"/><p>پایان</p>";
    if(LegacyRichLetterHtml.Sanitize(body)!=RichLetterHtml.Sanitize(body)) throw new Exception("Large body output changed");
    var before=Bench(()=>LegacyRichLetterHtml.Sanitize(body)); var after=Bench(()=>RichLetterHtml.Sanitize(body));
    var cache=new SanitizedLetterBody(true); cache.Get(body);
    var sw=Stopwatch.StartNew(); for(int i=0;i<100;i++)cache.Get(body); sw.Stop();
    Console.WriteLine($"payload_chars={size}; old_median_ms={before.ms:F2}; new_median_ms={after.ms:F2}; ratio={before.ms/after.ms:F2}; old_allocation_MiB={before.bytes/1048576.0:F2}; new_allocation_MiB={after.bytes/1048576.0:F2}; cached_100_ms={sw.Elapsed.TotalMilliseconds:F3}");
}
Console.WriteLine("Native .NET; synthetic inline payload, NOT decoded images, browser/WASM, production HTTP/SQL or end-to-end latency.");
'''

legacy = subprocess.check_output(['git', 'show', f'{BASELINE}:{SANITIZER.relative_to(REPO).as_posix()}'], cwd=REPO, text=True)
legacy = legacy.replace('public static class RichLetterHtml', 'public static class LegacyRichLetterHtml', 1)
env = os.environ.copy()
for key, value in {'DOTNET_CLI_TELEMETRY_OPTOUT': '1', 'DOTNET_PROCESSOR_COUNT': '1', 'DOTNET_gcServer': '0', 'DOTNET_GCHeapHardLimit': '0x28000000'}.items():
    env.setdefault(key, value)
with tempfile.TemporaryDirectory(prefix='letter-detail-benchmark-') as folder:
    work = Path(folder)
    # Paths inserted below are source-file paths from this checkout, never user HTML.
    from xml.sax.saxutils import escape
    (work/'Probe.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App"/><Compile Include="{escape(str(SANITIZER))}" Link="RichLetterHtml.cs"/><Compile Include="{escape(str(CACHE))}" Link="SanitizedLetterBody.cs"/></ItemGroup></Project>''')
    (work/'LegacyRichLetterHtml.cs').write_text(legacy)
    (work/'Program.cs').write_text(PROGRAM)
    subprocess.run([DOTNET, 'restore', 'Probe.csproj', '--disable-parallel', '-p:NuGetAudit=false', '-v:quiet'], cwd=work, env=env, check=True, timeout=120)
    subprocess.run([DOTNET, 'run', '--project', 'Probe.csproj', '--no-restore', '-p:UseSharedCompilation=false', '-v:quiet'], cwd=work, env=env, check=True, timeout=120)
