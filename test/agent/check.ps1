# Compile fixture-only checks outside the source tree. No client or account is needed.
$ErrorActionPreference = 'Stop'
$fw = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$target = Join-Path ([IO.Path]::GetTempPath()) ('ukadesk-check-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($target)
$src = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\pet'))
foreach ($suite in 'QuestionStateTest','DisplayPolicyTest','AsyncEnvelopeTest') {
    $exe = Join-Path $target "$suite.exe"
    & "$fw\csc.exe" /nologo /codepage:65001 /platform:x64 "/out:$exe" "$src\AgentQuestions.cs" "$src\AgentEvents.cs" "$src\CodexAsyncEnvelope.cs" "$src\AgentDisplayPolicy.cs" "$PSScriptRoot\$suite.cs"
    if ($LASTEXITCODE) { throw "$suite failed to compile" }
    & $exe
    if ($LASTEXITCODE) { throw "$suite failed" }
}
