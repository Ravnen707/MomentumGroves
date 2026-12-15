$ErrorActionPreference = 'Stop'
$executable = Join-Path $PSScriptRoot 'MomentumGroves.exe'
if (!(Test-Path -LiteralPath $executable -PathType Leaf)) { throw 'Extract the complete package before creating a shortcut.' }
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$link = Join-Path $desktop 'MomentumGroves Web.lnk'
if (Test-Path -LiteralPath $link) { throw 'Shortcut already exists. Review it before replacing it.' }
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$shortcut.TargetPath = $executable
$shortcut.WorkingDirectory = $PSScriptRoot
$shortcut.IconLocation = "$executable,0"
$shortcut.Save()
