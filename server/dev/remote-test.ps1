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

# ---- version note (encrypted)
$err = $alice.SetNote('Part.SLDPRT', 5, 'widened the slot')
Check "alice adds a note to v5 (error: '$err')" { $err -eq $null } 1
Check 'bob reads the note' { $bob.DecodeMeta(($bob.History('Part.SLDPRT') | Where-Object { $_['version'] -eq 5 })['note']) -eq 'widened the slot' } 5

# ---- 3D preview uploaded with a save, encrypted
[Probe]::Json = $null
Add-Type 'public static class Stl { public static byte[] Bytes(string rel) { return System.Text.Encoding.ASCII.GetBytes("solid p\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid"); } }'
$alice.PreviewProvider = [Delegate]::CreateDelegate([Func[string,byte[]]], [Stl].GetMethod('Bytes'))
[IO.File]::WriteAllText("$dirA\Part.SLDPRT", 'save three'); $alice.UploadAfterSave("$dirA\Part.SLDPRT")
Check 'alice saves v6 with a preview' { $alice.RequestSync(); ($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).Version -ge 6 } 15
Start-Sleep 2
$pv = (Invoke-WebRequest "$Url/api/projects/$proj/preview?path=Part.SLDPRT" -Headers @{ Authorization = 'Bearer ' + $cb.Token } -UseBasicParsing).Content
Check 'the preview on the server is encrypted (SSE1)' { [Text.Encoding]::ASCII.GetString($pv, 0, 4) -eq 'SSE1' } 1
$alice.PreviewProvider = $null
$alice.ReleaseWhenSynced("$dirA\Part.SLDPRT"); Start-Sleep 2

# ---- notes on files: @name notifies
$err = $alice.AddComment('Part.SLDPRT', "@$nameB can you check the hole size?")
Check "alice leaves a note for bob (error: '$err')" { $err -eq $null } 1
Check 'bob is notified' { [Probe]::Alerts -contains "comment|Part.SLDPRT|$nameA" } 10
Check 'bob reads it, decrypted' { $bob.DecodeMeta($bob.Comments('Part.SLDPRT')[0]['body']) -eq "@$nameB can you check the hole size?" } 5
Check 'the file shows 1 note' { $bob.RequestSync(); ($bob.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).Notes -eq 1 }

# ---- draft mode: bob's saves stay private until he publishes
$bob.RequestSync(); Start-Sleep 2
$null = $bob.TryLock("$dirB\Part.SLDPRT")
$err = $bob.StartDraft('Part.SLDPRT')
Check "bob turns on draft mode (error: '$err')" { $err -eq $null -and $bob.IsDraft('Part.SLDPRT') } 1
$vBefore = ($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).Version
[IO.File]::WriteAllText("$dirB\Part.SLDPRT", 'bob draft work'); $bob.UploadAfterSave("$dirB\Part.SLDPRT")
Start-Sleep 4; $alice.RequestSync(); Start-Sleep 2
Check "alice doesn't get the draft (still v$vBefore, old content)" { ($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).Version -eq $vBefore -and [IO.File]::ReadAllText("$dirA\Part.SLDPRT") -eq 'save three' } 3
$drafts = (Invoke-RestMethod "$Url/api/projects/$proj/drafts?path=Part.SLDPRT" -Headers @{ Authorization = 'Bearer ' + $cb.Token }).drafts
Check 'the draft is kept safe on the server' { $drafts.Count -ge 1 } 1
Check "bob's lock is kept while drafting (no auto-release)" { ($bob.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).LockedBy -eq $nameB } 3
$bob.Publish('Part.SLDPRT')
Check 'after Publish alice gets it' { $alice.RequestSync(); [IO.File]::ReadAllText("$dirA\Part.SLDPRT") -eq 'bob draft work' } 15
Check 'draft mode is off' { -not $bob.IsDraft('Part.SLDPRT') } 1

# ---- auto-release: a lock on a file that isn't open goes after the idle time
$bob.Cfg.AutoReleaseMinutes = 1
$f = $bob.GetType().GetField('closedSince', [Reflection.BindingFlags]'NonPublic,Instance')
$bob.RequestSync(); Start-Sleep 2
$f.GetValue($bob)['part.sldprt'] = [DateTime]::UtcNow.AddMinutes(-5)   # pretend it's been closed for 5 minutes
Check 'idle lock is released' { $bob.RequestSync(); $alice.RequestSync(); ($alice.Files() | Where-Object { $_.Path -eq 'Part.SLDPRT' }).LockedBy -eq $null } 15

# ---- milestones
$err = $alice.CreateMilestone('Sent to manufacturer')
Check "alice saves a milestone (error: '$err')" { $err -eq $null } 1
$ms = $bob.Milestones()[0]
$mdir = (New-Item -ItemType Directory -Force "$root\milestone").FullName
$err = $bob.DownloadMilestone($ms['files'], $mdir, $null)
Check "bob downloads the milestone, decrypted (error: '$err')" { $err -eq $null -and [IO.File]::ReadAllText("$mdir\Part.SLDPRT") -eq 'bob draft work' } 1

# ---- rename and delete for everyone (soft)
[IO.File]::WriteAllText("$dirA\Spare.SLDPRT", 'spare part'); $alice.UploadAfterSave("$dirA\Spare.SLDPRT")
Check 'bob gets Spare' { $bob.RequestSync(); Test-Path "$dirB\Spare.SLDPRT" }
$err = $bob.Rename('Spare.SLDPRT', 'Spacer.SLDPRT')
Check "bob renames Spare to Spacer (error: '$err')" { $err -eq $null } 1
Check "alice gets Spacer and her Spare moves aside" { $alice.RequestSync(); (Test-Path "$dirA\Spacer.SLDPRT") -and -not (Test-Path "$dirA\Spare.SLDPRT") }
Check 'her old copy is kept in .solidsync\deleted' { @(Get-ChildItem "$dirA\.solidsync\deleted" -Filter 'Spare*').Count -eq 1 } 1
$err = $alice.Delete('Spacer.SLDPRT')
Check "alice deletes Spacer for everyone (error: '$err')" { $err -eq $null } 1
Check "bob's Spacer moves aside, nothing erased" { $bob.RequestSync(); -not (Test-Path "$dirB\Spacer.SLDPRT") -and @(Get-ChildItem "$dirB\.solidsync\deleted" -Filter 'Spacer*').Count -eq 1 }
$d = $bob.Deleted() | Where-Object { $_['path'] -eq 'Spacer.SLDPRT' }
$err = $bob.Restore('Spacer.SLDPRT', [int]$d['version'] - 1)
Check "bob brings it back (error: '$err')" { $err -eq $null } 1
Check 'both have Spacer again' { $alice.RequestSync(); $bob.RequestSync(); (Test-Path "$dirA\Spacer.SLDPRT") -and (Test-Path "$dirB\Spacer.SLDPRT") }

# signing out: a removed/invalid session can't sync
$bad = New-Object SolidSync.Config; $bad.ServerUrl = $Url; $bad.Token = 'not-a-real-token'
$st = 0; try { (New-Object SolidSync.Api $bad).ListFiles() | Out-Null } catch { $st = $_.Exception.InnerException.Status }
Check 'a bad session token is refused (401)' { $st -eq 401 } 1
$wrong = 0; try { [SolidSync.Api]::Auth($Url, $false, "$nameA@example.com", 'wrong-password-123', $null, $null) | Out-Null } catch { $wrong = $_.Exception.InnerException.Status }
Check 'wrong account password is refused (401)' { $wrong -eq 401 } 1

$alice.Stop(); $bob.Stop(); $mallory.Stop()
"--- $fails failure(s). Test files: $root (safe to delete)"
