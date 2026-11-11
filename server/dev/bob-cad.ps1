# Acts as teammate "Bob" doing real CAD edits through the running SOLIDWORKS, on a COPY of a project part.
#   inspect <part>                                  download the latest version as Bob's copy and list its features
#   replace <part> <feature> <dx_mm> <dy_mm> <d_mm>  move a hole: new hole offset from <feature>, then delete <feature>
#   hole    <part> <feature> <dx_mm> <dy_mm> <d_mm>  add a hole offset from <feature>, keep <feature>
#   upload  <part>                                  lock as Bob, upload the copy as the next version, release
# The copy lives in solidsync\test-bob\Bob-<part>; the user's own files are never opened.
param([string]$Cmd, [string]$Part, [string]$A, [string]$B, [string]$C, [string]$D, [string]$Project = 'ftc')
$ErrorActionPreference = 'Stop'
$code = (Get-Content (Join-Path $PSScriptRoot '..\teamkey.txt') -Raw).Trim()   # sign-up code
$base = "http://localhost:8090/api/projects/$Project"
# Bob is a real account (bob@dev.test), created on first use. Unencrypted projects only: this script doesn't encrypt.
$creds = @{ email = 'bob@dev.test'; password = 'dev-account-pass-1' }
try { $s = Invoke-RestMethod 'http://localhost:8090/auth/login' -Method Post -ContentType 'application/json' -Body ($creds | ConvertTo-Json) }
catch { $s = Invoke-RestMethod 'http://localhost:8090/auth/register' -Method Post -ContentType 'application/json' -Body (($creds + @{ name = 'Bob'; teamCode = $code }) | ConvertTo-Json) }
$h = @{ Authorization = 'Bearer ' + $s.token }
$dir = (New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '..\..\test-bob')).FullName
$copy = Join-Path $dir ('Bob-' + $Part)
$exe = Join-Path $PSScriptRoot 'bobcad.exe'

switch ($Cmd) {
  'inspect' {
    Remove-Item $copy -Force -ErrorAction SilentlyContinue
    Invoke-WebRequest "$base/file?path=$Part" -Headers $h -OutFile $copy -UseBasicParsing
    & $exe inspect $copy
  }
  { $_ -in 'replace', 'hole' } { & $exe $Cmd $copy $A $B $C $D }
  'upload' {
    $cur = (Invoke-RestMethod "$base/files" -Headers $h).files | Where-Object { $_.path -eq $Part }
    Invoke-RestMethod "$base/lock" -Method Post -Headers $h -ContentType 'application/json' -Body (@{ path = $Part; version = $cur.version } | ConvertTo-Json) | Out-Null
    $r = Invoke-RestMethod "$base/file?path=$Part&baseVersion=$($cur.version)" -Method Put -Headers $h -ContentType 'application/octet-stream' -InFile $copy
    Invoke-RestMethod "$base/lock?path=$Part" -Method Delete -Headers $h | Out-Null
    "Bob uploaded $Part v$($r.version)"
  }
}
