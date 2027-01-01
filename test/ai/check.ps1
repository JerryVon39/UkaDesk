# Offline tests. Use a separate temp folder and a synthetic profile on each run.
$ErrorActionPreference='Stop'
$fw=Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$src=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\pet'))
$root=$env:CODEX_PROJECT_TEMP
if(!$root){$root=[IO.Path]::GetTempPath()}
$qa=Join-Path $root ('tmp\ukadesk-t-'+[guid]::NewGuid().ToString('N').Substring(0,12))
[void][IO.Directory]::CreateDirectory($qa)
$previous=@{}
foreach($name in 'TEMP','TMP','TMPDIR','CODEX_PROJECT_TEMP','QA_OUT'){
    $previous[$name]=[Environment]::GetEnvironmentVariable($name,'Process')
}
try{
    $env:CODEX_PROJECT_TEMP=$root
    $env:QA_OUT=$env:TEMP=$env:TMP=$env:TMPDIR=$qa
    foreach($suite in 'Provider','Storage','Persona','Conversation','Activity','QuipText','Capture','SceneChange','QuipMemory'){
        $exe=Join-Path $qa ($suite+'Test.exe')
        & "$fw\csc.exe" /nologo /langversion:5 /codepage:65001 /platform:x64 /r:System.Drawing.dll /r:System.Net.Http.dll /r:System.Security.dll /r:System.Web.Extensions.dll "/out:$exe" "$src\AiProvider.cs" "$src\AiConversation.cs" "$src\AiStorage.cs" "$src\AiPersonaStore.cs" "$src\AiActivity.cs" "$src\AiQuipText.cs" "$src\AiWindowCapture.cs" "$src\AiSceneChange.cs" "$src\AiQuipMemory.cs" "$PSScriptRoot\$($suite)Test.cs"
        if($LASTEXITCODE){throw "Build failed for $suite"}
        & $exe
        if($LASTEXITCODE){throw "Test failed for $suite"}
    }
}finally{
    foreach($key in $previous.Keys){[Environment]::SetEnvironmentVariable($key,$previous[$key],'Process')}
}
