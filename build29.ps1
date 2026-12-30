Set-Location -LiteralPath $PSScriptRoot
$native='C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs=@('Windows.Foundation','Windows.Media','Windows.Graphics','Windows.Globalization','Windows.Storage') | ForEach-Object {"/r:C:\Windows\System32\WinMetadata\$_.winmd"}
$refs+=@("/r:$native\System.Runtime.WindowsRuntime.dll","/r:System.Web.Extensions.dll","/r:lib\Microsoft.Web.WebView2.Core.dll","/r:lib\Microsoft.Web.WebView2.WinForms.dll")
foreach($n in 'System.Runtime','System.Threading.Tasks'){$refs+="/r:"+ (Get-ChildItem "C:\Windows\Microsoft.NET\assembly\GAC_MSIL\$n" -Filter "$n.dll" -Recurse |Select-Object -First 1).FullName}
if(Test-Path lib\brand.ico){$refs+='/win32icon:lib\brand.ico'}
& "$native\csc.exe" /nologo /optimize+ /target:winexe /platform:x64 /codepage:65001 /out:WatchLog29.exe $refs WatchLog29.cs










