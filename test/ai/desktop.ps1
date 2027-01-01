# Offline WPF interaction check in an unpacked throwaway copy.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Zip,[switch]$WindowTest)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$base=$env:CODEX_PROJECT_TEMP
if(!$base){$base=[IO.Path]::GetTempPath()}
$work=Join-Path $base ('tmp\ukadesk-chat-'+[guid]::NewGuid().ToString('N').Substring(0,12))
if(Test-Path $work){throw 'New QA directory required'}
$dir=Join-Path $work 'app'
$bin=Join-Path $dir 'pet'
$fw=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
Write-Output $work
[void][IO.Directory]::CreateDirectory($work)
$zipPath=(Get-Item -LiteralPath $Zip).FullName
[IO.Compression.ZipFile]::ExtractToDirectory($zipPath,$dir,[Text.Encoding]::UTF8)
if((Get-FileHash -LiteralPath "$bin\Pet.exe").Hash -ne (Get-FileHash -LiteralPath "$root\pet\Pet.exe").Hash){throw 'Expected the current build'}
$references=@("/r:$bin\Pet.exe","/r:$bin\Microsoft.Web.WebView2.Wpf.dll","/r:$bin\Microsoft.Web.WebView2.Core.dll",
    "/r:$fw\WPF\PresentationCore.dll","/r:$fw\WPF\PresentationFramework.dll","/r:$fw\WPF\WindowsBase.dll",
    "/r:$fw\System.Xaml.dll","/r:$fw\WPF\System.Speech.dll",'/r:System.Web.Extensions.dll','/r:System.Core.dll',
    '/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
$original=$env:TEMP,$env:TMP,$env:TMPDIR
try{
    $env:TEMP=$env:TMP=$env:TMPDIR=$work
    & "$fw\csc.exe" /nologo /codepage:65001 /platform:x64 "/out:$bin\DesktopTest.exe" "/win32manifest:$root\pet\app.manifest" $references "$PSScriptRoot\DesktopTest.cs"
    if($LASTEXITCODE){throw 'Failed to build desktop test'}
    $start=[Diagnostics.ProcessStartInfo]::new()
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $start.WorkingDirectory=$dir
    $start.FileName="$bin\DesktopTest.exe"
    $start.Arguments='--after-upgrade'
    $start.RedirectStandardOutput=$true
    $start.RedirectStandardError=$true
    $start.StandardOutputEncoding=[Text.Encoding]::UTF8
    foreach($key in @($start.Environment.Keys)){
        if($key -match '^(PET_|BGM_|QA_|UKA_|NODE_OPTIONS|NODE_PATH|ELECTRON_RUN_AS_NODE|CODEX_HOME|DSH_HOME|CODEX_THREAD_ID|DEEPSEEK_|OPENAI_)'){[void]$start.Environment.Remove($key)}
    }
    $start.Environment['CODEX_PROJECT_TEMP']=$base
    $start.Environment['CODEX_HOME']="$work\codex-home"
    $start.Environment['DSH_HOME']="$work\dsh-home"
    $start.Environment['WEBVIEW2_USER_DATA_FOLDER']="$work\webview"
    $start.Environment['BGM_BASE']=$start.Environment['BGM_BROADCAST_URL']='http://127.0.0.1:1'
    $start.Environment['QA_OUT']=$work
    if($WindowTest){
        & "$fw\csc.exe" /nologo /codepage:65001 /platform:x64 /target:winexe "/out:$bin\UkaStillFixture.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\UkaStillFixture.cs"
        if($LASTEXITCODE){throw 'Synthetic foreground build failed'}
        $start.Environment['QA_WINDOW_TEST']='1'
    }
    $proc=[Diagnostics.Process]::Start($start)
    $stdout=$proc.StandardOutput.ReadToEndAsync()
    $stderr=$proc.StandardError.ReadToEndAsync()
    try{if(!$proc.WaitForExit(80000)){throw 'Offline desktop test timed out'}}
    finally{
        if(!$proc.HasExited){$proc.Kill($true);[void]$proc.WaitForExit(3000)}
        $stdout.GetAwaiter().GetResult() | Tee-Object -FilePath "$work\ui.txt"
        $stderr.GetAwaiter().GetResult() | Set-Content "$work\err.txt" -Encoding utf8
    }
    if($proc.ExitCode -ne 0){throw 'Desktop test failed'}
}finally{$env:TEMP,$env:TMP,$env:TMPDIR=$original}
