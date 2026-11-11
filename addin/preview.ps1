# Renders the SolidSync panel outside SOLIDWORKS with live server data and saves preview.png next to this script.
# Usage: powershell -ExecutionPolicy Bypass -File preview.ps1 <serverUrl>    (key read from ..\server\teamkey.txt)
param([string]$Url)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Path (Join-Path $PSScriptRoot 'bin\SolidSync.Addin.dll')
$key = (Get-Content (Join-Path $PSScriptRoot '..\server\teamkey.txt') -Raw).Trim()
$dir = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '..\test-preview')).FullName
function Cfg($user) {
  $c = New-Object SolidSync.Config; $c.ServerUrl = $Url; $c.ProjectId = 'demo'; $c.LocalFolder = $dir
  $mail = "$user@preview.test"; $pw = 'preview-pass-123'
  if ($user -eq 'Bob') { $mail = 'bob@dev.test'; $pw = 'dev-account-pass-1' }   # the dev helper's account
  try { $r = [SolidSync.Api]::Auth($Url, $false, $mail, $pw, $null, $null) } catch { $r = [SolidSync.Api]::Auth($Url, $true, $mail, $pw, $user, $key) }
  $c.Token = $r['token']; $c.UserName = $r['name']; $c.Email = $mail; $c
}

$bob = New-Object SolidSync.Api (Cfg 'Bob')
try { $null = $bob.CreateProject('demo', $null, $null) } catch { }   # unencrypted test project, if the server was wiped
$engine = New-Object SolidSync.SyncEngine (Cfg 'Preview')
$engine.Start()
Start-Sleep 4
# Put the test assembly on the server (copy from the test folder; SOLIDWORKS isn't needed for the preview).
$asm = Join-Path $PSScriptRoot '..\test-project\test-projectRobot.SLDASM'
if ((Test-Path $asm) -and -not (Test-Path (Join-Path $dir 'test-projectRobot.SLDASM'))) {
  Copy-Item $asm $dir
}
$engine.RequestUploadNew(); Start-Sleep 4   # also re-uploads after the server was wiped
$null = $engine.TryLock((Join-Path $dir 'Axle.SLDPRT'))
try { $null = $bob.Lock('Plate.SLDPRT', 0) } catch { }
$bobOpen = New-Object 'System.Collections.Generic.List[string]'; $bobOpen.Add('Axle.SLDPRT'); $bobOpen.Add('Plate.SLDPRT')
$null = $bob.Heartbeat($bobOpen)
$null = $engine.StartDraft('Axle.SLDPRT')
$null = $engine.AddComment('Plate.SLDPRT', 'Check the hole spacing')
$engine.Note('Bob updated Axle.SLDPRT (v5)')
$engine.Note('Bob started editing Plate.SLDPRT')
$engine.RequestSync(); Start-Sleep 3

$form = New-Object System.Windows.Forms.Form
$form.FormBorderStyle = 'None'; $form.StartPosition = 'Manual'; $form.Location = New-Object System.Drawing.Point(40, 40)
$form.ClientSize = New-Object System.Drawing.Size(340, 900); $form.TopMost = $true; $form.ShowInTaskbar = $false
$ctl = [SolidSync.TaskPaneControl]::new([SolidSync.SwAddin]$null)
$ctl.Dock = 'Fill'; $form.Controls.Add($ctl)
$ctl.GetType().GetField('tourSeen', [Reflection.BindingFlags]'NonPublic,Instance').SetValue($ctl, $true)   # no auto-tour in plain shots
# Stand-in for SOLIDWORKS' dependency lookup: the assembly uses Axle + Plate, plus a made-up part outside the project folder.
$ctl.DependencyProvider = [Func[string, System.Collections.Generic.List[string]]] {
  param($full)
  $l = New-Object 'System.Collections.Generic.List[string]'
  if ($full -like '*.SLDASM') { $l.Add((Join-Path $dir 'Axle.SLDPRT')); $l.Add('D:\Old parts\Spacer.SLDPRT') }
  return ,$l
}
$form.Show(); [System.Windows.Forms.Application]::DoEvents()
$ctl.RefreshFrom($engine); [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 400; [System.Windows.Forms.Application]::DoEvents()
$r = $ctl.RectangleToScreen($ctl.ClientRectangle)
$bmp = New-Object System.Drawing.Bitmap $r.Width, $r.Height
$g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size)
$out = Join-Path $PSScriptRoot 'preview.png'; $bmp.Save($out)
# second shot: the "Other parts" tab
function Find($c, $name) { foreach ($k in $c.Controls) { if ($k.GetType().Name -eq $name) { return $k }; $f = Find $k $name; if ($f) { return $f } } }
$tabsCtl = Find $ctl 'GlassTabs'
if ($tabsCtl) {
  $tabsCtl.GetType().GetProperty('Selected').SetValue($tabsCtl, 1)
  [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.Application]::DoEvents()
  $g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size); $bmp.Save((Join-Path $PSScriptRoot 'preview-2.png'))
  $tabsCtl.GetType().GetProperty('Selected').SetValue($tabsCtl, 0)
}
# third shot: a part is open in SOLIDWORKS ("Open now"); fourth: searching
$bf = [Reflection.BindingFlags]'NonPublic,Instance'
$t = $ctl.GetType()
$t.GetField('activeRel', $bf).SetValue($ctl, 'Axle.SLDPRT')
$open = New-Object 'System.Collections.Generic.List[string]'; $open.Add('Axle.SLDPRT'); $open.Add('test-projectRobot.SLDASM')
$t.GetField('openRels', $bf).SetValue($ctl, $open)
$ctl.RefreshFrom($engine); [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.Application]::DoEvents()
$g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size); $bmp.Save((Join-Path $PSScriptRoot 'preview-3.png'))
$s = Find $ctl 'GlassSearch'
$box = $s.GetType().GetField('box', $bf).GetValue($s); $box.Text = 'pla'
[System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 300; [System.Windows.Forms.Application]::DoEvents()
$g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size); $bmp.Save((Join-Path $PSScriptRoot 'preview-4.png'))
# fifth shot: Plate is open but Bob is editing it ("Ask to release"), a nudge banner, and Bob showing as having Axle open
$box.Text = ''
$t.GetField('activeRel', $bf).SetValue($ctl, 'Plate.SLDPRT')
$ctl.RefreshFrom($engine); $ctl.ShowAlert('nudge', 'Axle.SLDPRT', 'Bob')
[System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 400; [System.Windows.Forms.Application]::DoEvents()
$g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size); $bmp.Save((Join-Path $PSScriptRoot 'preview-5.png'))
# sixth shot: guided tour, step 2 (hide the Axle part first so the Hidden tab has something)
$ctl.GetType().GetMethod('SetHidden', $bf).Invoke($ctl, @('Axle.SLDPRT', $true))
$tabsCtl.GetType().GetProperty('Selected').SetValue($tabsCtl, 2)
$ctl.StartTour(); $ctl.GetType().GetMethod('ShowStep', $bf).Invoke($ctl, @(1))
[System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 400; [System.Windows.Forms.Application]::DoEvents()
$g.CopyFromScreen($r.Location, [System.Drawing.Point]::Empty, $r.Size); $bmp.Save((Join-Path $PSScriptRoot 'preview-6.png'))
$ctl.GetType().GetMethod('SetHidden', $bf).Invoke($ctl, @('Axle.SLDPRT', $false))
$form.Close()

try { $bob.Unlock('Plate.SLDPRT') } catch { }
$engine.ReleaseWhenSynced((Join-Path $dir 'Axle.SLDPRT')); Start-Sleep 2
$engine.Stop()
"saved $out"
