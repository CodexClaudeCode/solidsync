# Two simulated teammates run the add-in's real SyncEngine against a server URL (e.g. the public tunnel).
# Usage: powershell -ExecutionPolicy Bypass -File dev\remote-test.ps1 <serverUrl>   (key read from ..\teamkey.txt)
param([string]$Url, [string]$Key)
$ErrorActionPreference = 'Stop'
# The key can start with '-', which PowerShell mistakes for a parameter, so default to the server's key file.
if (-not $Key) { $Key = (Get-Content (Join-Path $PSScriptRoot '..\teamkey.txt') -Raw).Trim() }
$dll = Join-Path $PSScriptRoot '..\..\addin\bin\SolidSync.Addin.dll'
Add-Type -Path $dll
$root = Join-Path $PSScriptRoot '..\..\test-remote'
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
$dirA = (New-Item -ItemType Directory -Force "$root\alice").FullName
$dirB = (New-Item -ItemType Directory -Force "$root\bob").FullName
$proj = 'remote-' + (Get-Date -Format 'HHmmss')

function Cfg($user, $folder) { $c = New-Object SolidSync.Config; $c.ServerUrl = $Url; $c.TeamKey = $Key; $c.UserName = $user; $c.ProjectId = $proj; $c.LocalFolder = $folder; $c }
$ca = Cfg 'RemoteAlice' $dirA; $cb = Cfg 'RemoteBob' $dirB
(New-Object SolidSync.Api $ca).CreateProject($proj) | Out-Null
$alice = New-Object SolidSync.SyncEngine $ca
$bob = New-Object SolidSync.SyncEngine $cb
$alice.Start(); $bob.Start()
$fails = 0
function Check($name, [scriptblock]$cond, $timeoutSec = 15) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($sw.Elapsed.TotalSeconds -lt $timeoutSec) { if (& $cond) { "PASS  $name  ({0:N1}s)" -f $sw.Elapsed.TotalSeconds; return }; Start-Sleep -Milliseconds 200 }
  "FAIL  $name"; $script:fails++
}

Check 'both connected live over the internet' { $alice.Connected -and $bob.Connected }
Check 'both see each other online' { ($alice.Online() -contains 'RemoteBob') -and ($bob.Online() -contains 'RemoteAlice') }
[IO.File]::WriteAllBytes("$dirA\Part.SLDPRT", [byte[]](1..200000 | ForEach-Object { $_ % 251 }))
$alice.RequestUploadNew()
Check 'alice uploads a 200 KB part' { $alice.Files().Count -eq 1 }
Check 'bob receives it' { (Test-Path "$dirB\Part.SLDPRT") -and (Get-Item "$dirB\Part.SLDPRT").Length -eq 200000 }
Check "bob's copy is read-only" { (Get-Item "$dirB\Part.SLDPRT").IsReadOnly }
Check 'bob takes the lock' { $bob.TryLock("$dirB\Part.SLDPRT") -eq $null } 5
$msg = $alice.TryLock("$dirA\Part.SLDPRT")
Check "alice is told: '$msg'" { $msg -like 'RemoteBob is editing*' } 1
[IO.File]::WriteAllText("$dirB\Part.SLDPRT", 'bob changed it')
$bob.UploadAfterSave("$dirB\Part.SLDPRT")
Check "alice gets bob's save" { (Test-Path "$dirA\Part.SLDPRT") -and [IO.File]::ReadAllText("$dirA\Part.SLDPRT") -eq 'bob changed it' }
$bob.ReleaseWhenSynced("$dirB\Part.SLDPRT")
Check 'after release alice can lock' { $alice.RequestSync(); $alice.TryLock("$dirA\Part.SLDPRT") -eq $null }
$alice.ReleaseWhenSynced("$dirA\Part.SLDPRT")
Start-Sleep 2

# Pause: bob holds teammates' updates until he unpauses.
$bob.Paused = $true
$null = $alice.TryLock("$dirA\Part.SLDPRT")
[IO.File]::WriteAllText("$dirA\Part.SLDPRT", 'alice v3')
$alice.UploadAfterSave("$dirA\Part.SLDPRT")
Start-Sleep 4
Check 'paused bob does not get alice v3 yet' { [IO.File]::ReadAllText("$dirB\Part.SLDPRT") -eq 'bob changed it' } 1
$bob.Paused = $false; $bob.RequestSync()
Check 'unpaused bob catches up to v3' { [IO.File]::ReadAllText("$dirB\Part.SLDPRT") -eq 'alice v3' }
$alice.ReleaseWhenSynced("$dirA\Part.SLDPRT")
Start-Sleep 2

# History + restore: put v1 (the original 200 KB part) back for everyone.
Check 'history lists 3 versions' { $alice.History('Part.SLDPRT').Count -eq 3 } 5
$err = $bob.Restore('Part.SLDPRT', 1)
Check "bob restores v1 (error: '$err')" { $err -eq $null } 1
Check 'both copies are the original again' { (Get-Item "$dirA\Part.SLDPRT").Length -eq 200000 -and (Get-Item "$dirB\Part.SLDPRT").Length -eq 200000 }
$alice.Stop(); $bob.Stop()
"--- $fails failure(s). Test files: $root (safe to delete)"
