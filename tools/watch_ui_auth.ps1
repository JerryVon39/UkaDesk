# Per-test, read-only observer. It never interacts with the credential UI.
param([Parameter(Mandatory=$true)][int]$TestPid)
$ErrorActionPreference = 'Stop'
$test = [Diagnostics.Process]::GetProcessById($TestPid)
$session = $test.SessionId
$names = @('CredentialUIBroker','CredentialDialogBroker','UserConsentVerifier','BioEnrollmentHost','PinEnrollmentHost')
$known = @{}
function Get-AuthWindows {
    foreach ($name in $names) {
        foreach ($proc in [Diagnostics.Process]::GetProcessesByName($name)) {
            try {
                if ($proc.SessionId -eq $session) {
                    # Observe process identity only. Never query titles, tokens or input.
                    "$name-$($proc.Id)"
                }
            } catch [InvalidOperationException] {
                # A short-lived broker can exit while the snapshot is being collected.
            } finally { $proc.Dispose() }
        }
    }
}
$watcher = $null
$subscribed = $false
try {
    foreach ($item in Get-AuthWindows) { $known[$item]=$true }
    # On editions with Shell-Core logging, also stop when account activation
    # reuses an existing credential host. No event payload is persisted.
    try {
        $channel = 'Microsoft-Windows-Shell-Core/Operational'
        $filter = "*[System[(EventID=62404)] and EventData[Data='msa-wam']]"
        $query = New-Object System.Diagnostics.Eventing.Reader.EventLogQuery($channel, [System.Diagnostics.Eventing.Reader.PathType]::LogName, $filter)
        $watcher = New-Object System.Diagnostics.Eventing.Reader.EventLogWatcher($query)
        Register-ObjectEvent -InputObject $watcher -EventName EventRecordWritten -SourceIdentifier UkaUiAccount | Out-Null
        $subscribed = $true
        $watcher.Enabled = $true
    } catch {
        # Some Windows images do not expose that channel. The broker watcher
        # remains mandatory; the extra event subscription is optional.
        if ($subscribed) { Unregister-Event -SourceIdentifier UkaUiAccount; $subscribed=$false }
    }
    [Console]::WriteLine('READY')
    [Console]::Out.Flush()
    while (!$test.HasExited) {
        if ($subscribed -and (Get-Event -SourceIdentifier UkaUiAccount -ErrorAction SilentlyContinue)) {
            [Console]::WriteLine('ALERT account')
            exit 42
        }
        $now = @{}
        foreach ($item in Get-AuthWindows) {
            if (!$known.ContainsKey($item)) {
                [Console]::WriteLine('ALERT broker')
                exit 42
            }
            $now[$item]=$true
        }
        $known=$now
        Start-Sleep -Milliseconds 220
    }
} finally {
    if ($subscribed) { Unregister-Event -SourceIdentifier UkaUiAccount }
    if ($null -ne $watcher) { $watcher.Dispose() }
    $test.Dispose()
}
