# Renders the SolidSync panel outside SOLIDWORKS with live server data and saves preview*.png next to this script.
# Usage: powershell -ExecutionPolicy Bypass -File preview.ps1 <serverUrl>    (sign-up code read from ..\server\teamkey.txt)
# Test data only: copies of the test parts in ..\test-project, renamed, in ..\test-preview (never the user's real files).
param([string]$Url)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Path (Join-Path $PSScriptRoot 'bin\SolidSync.Addin.dll')
$key = (Get-Content (Join-Path $PSScriptRoot '..\server\teamkey.txt') -Raw).Trim()
$src = Join-Path $PSScriptRoot '..\test-project'
$dir = Join-Path $PSScriptRoot '..\test-preview'
Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue   # a fresh copy each run, so the server and folder agree
$dir = (New-Item -ItemType Directory -Force $dir).FullName
$gearbox = 'Input_Shaft','Gear_32T','Gear_48T','Housing_Left','Housing_Right','Bearing_6204','Bearing_6205','Oil_Seal_35','Spacer_10mm'
foreach ($n in $gearbox) { Copy-Item (Join-Path $src ($(if ($n -like 'Housing*' -or $n -like 'Spacer*') { 'Plate' } else { 'Axle' }) + '.SLDPRT')) (Join-Path $dir "$n.SLDPRT") }
Copy-Item (Join-Path $src 'Axle.SLDPRT') (Join-Path $dir 'Motor_Mount.SLDPRT')
Copy-Item (Join-Path $src 'Plate.SLDPRT') (Join-Path $dir 'Bumper_Front.SLDPRT')
Copy-Item (Join-Path $src 'Plate.SLDPRT') (Join-Path $dir 'Sensor_Bracket.SLDPRT')
Copy-Item (Join-Path $src 'test-projectRobot.SLDASM') (Join-Path $dir 'Drivetrain.SLDASM')
Copy-Item (Join-Path $src 'test-projectRobot.SLDASM') (Join-Path $dir 'Gearbox.SLDASM')
Get-ChildItem $dir -File | ForEach-Object { $_.IsReadOnly = $false }

function Cfg($user, $project) {
  $c = New-Object SolidSync.Config; $c.ServerUrl = $Url; $c.ProjectId = $project; $c.LocalFolder = $dir; $c.AutoReleaseMinutes = 0
  $mail = "$user@preview.test"; $pw = 'preview-pass-123'
  if ($user -eq 'Bob') { $mail = 'bob@dev.test'; $pw = 'dev-account-pass-1' }   # the dev helper's account
  try { $r = [SolidSync.Api]::Auth($Url, $false, $mail, $pw, $null, $null) } catch { $r = [SolidSync.Api]::Auth($Url, $true, $mail, $pw, $user, $key) }
  $c.Token = $r['token']; $c.UserName = $r['name']; $c.Email = $mail; $c
}
$proj = 'preview-' + (Get-Date -Format 'HHmmss')
$bobCfg = Cfg 'Bob' $proj
$bob = New-Object SolidSync.Api $bobCfg
$null = $bob.CreateProject($proj, [NullString]::Value, [NullString]::Value)
$engine = New-Object SolidSync.SyncEngine (Cfg 'Preview' $proj)
$engine.Start(); Start-Sleep 3
$engine.RequestUploadNew(); Start-Sleep 6
$full = { param($n) Join-Path $dir $n }
# your bench: editing Gear_32T, a private draft of Housing_Left
$null = $engine.TryLock((& $full 'Gear_32T.SLDPRT'))
$null = $engine.TryLock((& $full 'Housing_Left.SLDPRT')); $null = $engine.StartDraft('Housing_Left.SLDPRT')
# teammates: Bob edits Input_Shaft and Motor_Mount, has Housing_Right open, left a note, and saved a newer Gear_48T (held back by Pause)
try { $null = $bob.Lock('Input_Shaft.SLDPRT', 0); $null = $bob.Lock('Motor_Mount.SLDPRT', 0) } catch { }
$open = New-Object 'System.Collections.Generic.List[string]'; $open.Add('Housing_Right.SLDPRT'); $open.Add('Input_Shaft.SLDPRT')
$null = $bob.Heartbeat($open)
$bob.AddComment('Housing_Left.SLDPRT', 'Q2hlY2sgdGhlIGJvbHQgcGF0dGVybg==', (New-Object 'System.Collections.Generic.List[string]'))
$engine.Paused = $true
$bytes = [IO.File]::ReadAllBytes((& $full 'Gear_48T.SLDPRT')) + [byte[]](1,2,3)
$null = $bob.Upload('Gear_48T.SLDPRT', $bytes, 1, [NullString]::Value)
$engine.Note('Bob saved Input_Shaft (v2)')
$engine.Note('Bob left a note on Housing_Left')
$engine.RequestSync(); Start-Sleep 3

$form = New-Object System.Windows.Forms.Form
$form.FormBorderStyle = 'None'; $form.StartPosition = 'Manual'; $form.Location = New-Object System.Drawing.Point(40, 40)
$form.ClientSize = New-Object System.Drawing.Size(340, 940); $form.TopMost = $true; $form.ShowInTaskbar = $false
$ctl = [SolidSync.TaskPaneControl]::new([SolidSync.SwAddin]$null)
$ctl.Dock = 'Fill'; $form.Controls.Add($ctl)
$bf = [Reflection.BindingFlags]'NonPublic,Instance'
$t = $ctl.GetType()
$t.GetField('tourSeen', $bf).SetValue($ctl, $true)   # no auto-tour in plain shots
# Stand-in for SOLIDWORKS' dependency lookup: Drivetrain holds Gearbox and three parts; Gearbox holds nine parts.
Add-Type -ReferencedAssemblies System.Core 'using System; using System.Collections.Generic; using System.IO; public static class Deps {
  public static string Dir; public static string[] Gear;
  public static List<string> Of(string full) { var l = new List<string>(); var n = Path.GetFileName(full);
    if (n == "Drivetrain.SLDASM") { l.Add(Path.Combine(Dir, "Gearbox.SLDASM")); l.Add(Path.Combine(Dir, "Motor_Mount.SLDPRT")); l.Add(Path.Combine(Dir, "Bumper_Front.SLDPRT")); l.Add(@"D:\Old parts\Wheel_Hub.SLDPRT"); }
    if (n == "Gearbox.SLDASM") foreach (var g in Gear) l.Add(Path.Combine(Dir, g + ".SLDPRT"));
    if (n == "test-projectRobot.SLDASM") { l.Add(Path.Combine(Dir, "Axle.SLDPRT")); }
    return l; } }'
[Deps]::Dir = $dir; [Deps]::Gear = $gearbox
$ctl.DependencyProvider = [Delegate]::CreateDelegate([Func[string, System.Collections.Generic.List[string]]], [Deps].GetMethod('Of'))
$form.Show(); [System.Windows.Forms.Application]::DoEvents()
$t.GetField('activeRel', $bf).SetValue($ctl, 'Housing_Right.SLDPRT')
$openNow = New-Object 'System.Collections.Generic.List[string]'; $openNow.Add('Gear_32T.SLDPRT'); $openNow.Add('Housing_Right.SLDPRT'); $openNow.Add('Drivetrain.SLDASM')
$t.GetField('openRels', $bf).SetValue($ctl, $openNow)
$ctl.RefreshFrom($engine)
$lb = $t.GetField('files', $bf).GetValue($ctl)
for ($i = 0; $i -lt $lb.Items.Count; $i++) { if ($lb.Items[$i].Rel -eq 'Gear_32T.SLDPRT') { $lb.SelectedIndex = $i } }
$lb.TopIndex = 0
for ($i = 0; $i -lt 8; $i++) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 400; $ctl.RefreshFrom($engine) }   # let thumbnails arrive
$engine.Paused = $false; $engine.RequestSync(); Start-Sleep 2; $ctl.RefreshFrom($engine)
$r = $ctl.RectangleToScreen($ctl.ClientRectangle)
$bmp = New-Object System.Drawing.Bitmap $r.Width, $r.Height
$g = [System.Drawing.Graphics]::FromImage($bmp)
function Shot($name) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.Application]::DoEvents()
  $g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size); $bmp.Save((Join-Path $PSScriptRoot $name)) }
Shot 'preview.png'
# second: searching across the whole tree
function Find($c, $name) { foreach ($k in $c.Controls) { if ($k.GetType().Name -eq $name) { return $k }; $f = Find $k $name; if ($f) { return $f } } }
$s = Find $ctl 'GlassSearch'
$box = $s.GetType().GetField('box', $bf).GetValue($s); $box.Visible = $true; $box.Text = 'hous'
Shot 'preview-2.png'
$box.Text = ''; $box.Visible = $false
# the Projects tab
$tb = $t.GetField('tabs', $bf).GetValue($ctl); $tb.Selected = 3
for ($i = 0; $i -lt 12; $i++) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 250 }
Shot 'preview-4.png'
$tb.Selected = 0
# third: a teammate nudges you (the search above cleared the selection, so pick Gear_32T again)
for ($i = 0; $i -lt $lb.Items.Count; $i++) { if ($lb.Items[$i].Rel -eq 'Gear_32T.SLDPRT') { $lb.SelectedIndex = $i } }
$ctl.ShowAlert('nudge', 'Gear_32T.SLDPRT', 'Bob')
Shot 'preview-3.png'
$form.Close()

try { $bob.Unlock('Input_Shaft.SLDPRT'); $bob.Unlock('Motor_Mount.SLDPRT') } catch { }
$engine.Stop()
"saved $(Join-Path $PSScriptRoot 'preview.png')"
