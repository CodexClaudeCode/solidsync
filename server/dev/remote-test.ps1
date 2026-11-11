# Two simulated teammates (real accounts, real end-to-end encryption) run the add-in's SyncEngine against a server URL.
# Usage: powershell -ExecutionPolicy Bypass -File dev\remote-test.ps1 <serverUrl>   (sign-up code read from ..\teamkey.txt)
param([string]$Url, [string]$Code)
$ErrorActionPreference = 'Stop'
if (-not $Code) { $Code = (Get-Content (Join-Path $PSScriptRoot '..\teamkey.txt') -Raw).Trim() }
Add-Type -Path (Join-Path $PSScriptRoot '..\..\addin\bin\SolidSync.Addin.dll')
$root = Join-Path $PSScriptRoot '..\..\test-remote'
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
$dirA = (New-Item -ItemType Directory -Force "$root\alice").FullName
$dirB = (New-Item -ItemType Directory -Force "$root\bob").FullName
$dirC = (New-Item -ItemType Directory -Force "$root\mallory").FullName
$sfx = Get-Date -Format 'HHmmss'
$proj = "remote-$sfx"; $projPass = 'project-secret-' + $sfx
$nameA = "alice$sfx"; $nameB = "bob$sfx"; $nameC = "mallory$sfx"

function NewUser($name, $folder, $password) {
  $r = [SolidSync.Api]::Auth($Url, $true, "$name@example.com", 'account-password-1', $name, $Code)
  $c = New-Object SolidSync.Config
  $c.ServerUrl = $Url; $c.Email = $r['email']; $c.UserName = $r['name']; $c.Token = $r['token']
  $c.ProjectId = $proj; $c.ProjectPassword = $password; $c.LocalFolder = $folder
  $c
}
$ca = NewUser $nameA $dirA $projPass
$cb = NewUser $nameB $dirB $projPass
$cc = NewUser $nameC $dirC 'a-wrong-project-password'
$salt = $null; $check = $null
$null = [SolidSync.Vault]::CreateNew($projPass, [ref]$salt, [ref]$check)
(New-Object SolidSync.Api $ca).CreateProject($proj, $salt, $check) | Out-Null

$alice = New-Object SolidSync.SyncEngine $ca
$bob = New-Object SolidSync.SyncEngine $cb
$mallory = New-Object SolidSync.SyncEngine $cc
$alice.Start(); $bob.Start(); $mallory.Start()
$fails = 0
function Check($name, [scriptblock]$cond, $timeoutSec = 15) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ($sw.Elapsed.TotalSeconds -lt $timeoutSec) { if (& $cond) { "PASS  $name  ({0:N1}s)" -f $sw.Elapsed.TotalSeconds; return }; Start-Sleep -Milliseconds 200 }
  "FAIL  $name"; $script:fails++
}

Check 'accounts connected live' { $alice.Connected -and $bob.Connected }
Check 'they see each other online, by account name' { ($alice.Online() -contains $nameB) -and ($bob.Online() -contains $nameA) }
$secret = 'TOP-SECRET-GEOMETRY-' + $sfx
$bytes = [Text.Encoding]::ASCII.GetBytes($secret * 5000)
[IO.File]::WriteAllBytes("$dirA\Part.SLDPRT", $bytes)
$alice.RequestUploadNew()
Check 'alice uploads a 100 KB part' { $alice.Files().Count -eq 1 }
Check 'bob receives and decrypts it, byte for byte' { (Test-Path "$dirB\Part.SLDPRT") -and (Get-Item "$dirB\Part.SLDPRT").Length -eq $bytes.Length -and
  [Convert]::ToBase64String([IO.File]::ReadAllBytes("$dirB\Part.SLDPRT")) -eq [Convert]::ToBase64String($bytes) }

# what the server actually stores
$raw = (Invoke-WebRequest "$Url/api/projects/$proj/file?path=Part.SLDPRT" -Headers @{ Authorization = 'Bearer ' + $ca.Token } -UseBasicParsing).Content
Check 'server copy is ciphertext (no plaintext inside, starts with SSE1)' { -not [Text.Encoding]::ASCII.GetString($raw).Contains('TOP-SECRET') -and [Text.Encoding]::ASCII.GetString($raw, 0, 4) -eq 'SSE1' } 1
Check 'server copy is not larger than the file plus overhead' { $raw.Length -lt $bytes.Length + 200 } 1
Check 'wrong project password: mallory gets nothing' { $mallory.Status -like 'Wrong project password*' } 20
Check 'mallory has no files' { -not (Test-Path "$dirC\Part.SLDPRT") } 1

Check "bob's copy is read-only" { (Get-Item "$dirB\Part.SLDPRT").IsReadOnly }
Check 'bob takes the lock' { $bob.TryLock("$dirB\Part.SLDPRT") -eq $null } 5
$msg = $alice.TryLock("$dirA\Part.SLDPRT")
Check "alice is told: '$msg'" { $msg -like "$nameB is editing*" } 1
[IO.File]::WriteAllText("$dirB\Part.SLDPRT", 'bob changed it')
$bob.UploadAfterSave("$dirB\Part.SLDPRT")
Check "alice gets bob's encrypted save" { [IO.File]::ReadAllText("$dirA\Part.SLDPRT") -eq 'bob changed it' }
$bob.ReleaseWhenSynced("$dirB\Part.SLDPRT")
Check 'after release alice can lock' { $alice.RequestSync(); $alice.TryLock("$dirA\Part.SLDPRT") -eq $null }
$alice.ReleaseWhenSynced("$dirA\Part.SLDPRT")
Start-Sleep 2

# history + restore of encrypted versions: v1 is the original 100 KB part again
Check 'history lists 2 versions' { $alice.History('Part.SLDPRT').Count -eq 2 } 5
$err = $bob.Restore('Part.SLDPRT', 1)
Check "bob restores v1 (error: '$err')" { $err -eq $null } 1
Check 'both copies are the original again after decrypting v1' { (Get-Item "$dirA\Part.SLDPRT").Length -eq $bytes.Length -and (Get-Item "$dirB\Part.SLDPRT").Length -eq $bytes.Length }

# ---- who has it open
Add-Type 'using System; using System.Collections.Generic; public static class Probe { public static List<string> Alerts = new List<string>(); public static string Json = null;
  public static void Alert(string t, string p, string f) { lock (Alerts) Alerts.Add(t + "|" + p + "|" + f); }
  public static string Meta(string rel) { return Json; } }'
$alice.add_Alert([Delegate]::CreateDelegate([Action[string,string,string]], [Probe].GetMethod('Alert')))
$bob.add_Alert([Delegate]::CreateDelegate([Action[string,string,string]], [Probe].GetMethod('Alert')))
$bob.SetOpen([Collections.Generic.List[string]]@('part.sldprt'))
Check "alice sees that $nameB has Part.SLDPRT open (case-insensitive)" { $alice.RequestSync(); ($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).OpenBy -contains $nameB }
$bob.SetOpen([Collections.Generic.List[string]]@())
Check 'and stops seeing it when bob closes it' { $alice.RequestSync(); -not (($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).OpenBy -contains $nameB) }

# ---- ask to release
$null = $bob.TryLock("$dirB\Part.SLDPRT")
Check 'alice asks bob to release' { $alice.RequestSync(); $alice.Nudge('Part.SLDPRT') -eq $null } 5
Check 'bob is nudged (alert names alice)' { [Probe]::Alerts -contains "nudge|Part.SLDPRT|$nameA" } 10
$bob.ReleaseWhenSynced("$dirB\Part.SLDPRT")
Check 'alice is told it is free' { [Probe]::Alerts -contains "lock.free|Part.SLDPRT|" } 15

# ---- what changed (change details are encrypted too)
$j1 = '{"f":[{"n":"Boss-Extrude1","t":"Extrusion","d":{"D1|mm":87.5}},{"n":"Cut-Extrude2","t":"ICE","d":{"D1|mm":6}},{"n":"Cut-Extrude3","t":"ICE","d":{}}]}'
$j2 = '{"f":[{"n":"Boss-Extrude1","t":"Extrusion","d":{"D1|mm":87.5}},{"n":"Cut-Extrude2","t":"ICE","d":{"D1|mm":8}},{"n":"Boss-Extrude2","t":"Extrusion","d":{}}]}'
$alice.MetaProvider = [Delegate]::CreateDelegate([Func[string,string]], [Probe].GetMethod('Meta'))
$null = $alice.TryLock("$dirA\Part.SLDPRT")
[Probe]::Json = $j1; [IO.File]::WriteAllText("$dirA\Part.SLDPRT", 'save one'); $alice.UploadAfterSave("$dirA\Part.SLDPRT")
Check 'alice saves with change details (v4)' { $alice.RequestSync(); ($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).Version -ge 4 } 15
[Probe]::Json = $j2; [IO.File]::WriteAllText("$dirA\Part.SLDPRT", 'save two'); $alice.UploadAfterSave("$dirA\Part.SLDPRT")
Check 'alice saves again (v5)' { $alice.RequestSync(); ($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).Version -ge 5 } 15
Start-Sleep 2
$hist = $alice.History('Part.SLDPRT')
$raw5 = $hist[0]['meta']
Check 'server stores the details as ciphertext, not JSON' { $raw5 -and -not ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($raw5))).Contains('Boss-Extrude') } 1
$summary = [SolidSync.Summary]::Diff($alice.DecodeMeta($hist[1]['meta']), $alice.DecodeMeta($hist[0]['meta']))
Check "summary reads: '$summary'" { $summary -eq "Added Boss-Extrude2; Removed Cut-Extrude3; Cut-Extrude2: D1 6 $([char]0x2192) 8 mm" } 1
Check 'no details on one side gives an empty summary' { [SolidSync.Summary]::Diff($null, $j2) -eq '' } 1

# signing out: a removed/invalid session can't sync
$bad = New-Object SolidSync.Config; $bad.ServerUrl = $Url; $bad.Token = 'not-a-real-token'
$st = 0; try { (New-Object SolidSync.Api $bad).ListFiles() | Out-Null } catch { $st = $_.Exception.InnerException.Status }
Check 'a bad session token is refused (401)' { $st -eq 401 } 1
$wrong = 0; try { [SolidSync.Api]::Auth($Url, $false, "$nameA@example.com", 'wrong-password-123', $null, $null) | Out-Null } catch { $wrong = $_.Exception.InnerException.Status }
Check 'wrong account password is refused (401)' { $wrong -eq 401 } 1

$alice.Stop(); $bob.Stop(); $mallory.Stop()
"--- $fails failure(s). Test files: $root (safe to delete)"
