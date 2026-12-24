[CmdletBinding()]
param([ValidatePattern('\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:\.[1-9][0-9]*)?\z')][string]$Version = '0.0')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$work = Join-Path $root "artifacts/web/$([guid]::NewGuid().ToString('N'))"
$source = "$work/source"
$name = "MomentumGroves-Web-$Version-win-x64"
$app = "$work/$name"
$dotnet = "$HOME\.dotnet\dotnet.exe"
if (!(Test-Path -LiteralPath $dotnet) -or !(& $dotnet --list-sdks | Where-Object { $_ -match '^10\.' })) {
    $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
}

# Isolate SDK content discovery and static asset manifests from local configuration and uploads.
$projects = 'Web','MomentumGroves.Browser','MomentumGroves.Core','MomentumGroves.Infrastructure','MomentumGroves.Infrastructure.Server'
$files = git -C $root -c core.quotepath=false ls-files --cached -- Directory.Build.targets @projects
if ($LASTEXITCODE) { throw 'Cannot enumerate tracked Web inputs.' }
$inputs = $files | Where-Object {
    $_ -notmatch '/tests/' -and ($_ -match '\.(cs|csproj|cshtml|targets)$' -or
        $_ -match '^Web/wwwroot/(css|js|Logo)/.+\.(css|js|png|jpg|webp)$' -or
        $_ -eq 'Web/.env.example' -or $_ -eq 'Web/src/Data/frida-fiber.json')
}
# Never pick up runtime gallery uploads, even in a developer checkout.
$gallery = git -C $root -c core.quotepath=false ls-files -- Web/wwwroot/TrainingImages
if ($LASTEXITCODE) { throw 'Cannot enumerate bundled training images.' }
$inputs += $gallery | Where-Object { $_ -match '\.(jpg|jpeg|png|webp)$' -and $_ -notmatch '/(cloud-)?[a-f0-9]{32}_' }
$inputs += 'Web/MomentumGroves.ico'
foreach ($file in ($inputs | Sort-Object -Unique)) {
    $target = Join-Path $source $file
    [void][IO.Directory]::CreateDirectory((Split-Path $target))
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target
}

& $dotnet publish "$source/Web/MomentumGroves.csproj" -c Release -r win-x64 --self-contained true -o $app -p:StandaloneWeb=true -p:Version=$Version
if ($LASTEXITCODE) { throw "Web publication failed ($LASTEXITCODE)." }

Get-ChildItem -LiteralPath $app -Filter '*.pdb' -File | Remove-Item
Copy-Item "$PSScriptRoot/CreateShortcut.ps1","$root/Web/docs/Windows.md" -Destination $app
@{ application = 'Web'; version = $Version; runtime = 'win-x64' } | ConvertTo-Json | Set-Content "$app/version.json" -Encoding ASCII

$required = 'MomentumGroves.exe','MomentumGroves.dll','coreclr.dll','hostfxr.dll','hostpolicy.dll','e_sqlite3.dll',
    'Microsoft.AspNetCore.Mvc.Razor.dll','MomentumGroves.staticwebassets.endpoints.json','src/Data/frida-fiber.json',
    'wwwroot/js/app.js','wwwroot/js/admin/web-update.js','wwwroot/nutrition-runtime/_framework/dotnet.js'
foreach ($file in $required) {
    if (!(Test-Path -LiteralPath "$app/$file" -PathType Leaf)) { throw "Missing published file $file" }
}
if (!(Get-ChildItem "$app/wwwroot/nutrition-runtime/_framework/MomentumGroves.Browser.*.wasm")) { throw 'Missing browser assembly.' }

$forbidden = '(?i)[a-z]:[\\/]+Users[\\/]|sb_secret_[\w-]{20,}|eyJ[\w-]{12,}\.eyJ[\w-]{12,}\.[\w-]{12,}|-----BEGIN [\w ]*PRIVATE KEY|postgres(?:ql)?://[^\s]+@'
$inventory = foreach ($file in Get-ChildItem -LiteralPath $app -File -Recurse -Force) {
    $relative = $file.FullName.Substring($app.Length + 1).Replace('\','/')
    if ($relative -notmatch '^(?:[^/]+\.(?:dll|exe)|MomentumGroves(?:\.Browser)?\.(?:runtimeconfig|deps|staticwebassets\.endpoints)\.json|src/Data/frida-fiber\.json|wwwroot/.+\.(?:js|css|png|jpe?g|webp|wasm)(?:\.br|\.gz)?|Windows\.md|CreateShortcut\.ps1|version\.json)$') {
        throw "Unexpected published file $relative"
    }
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $content = [Text.Encoding]::ASCII.GetString($bytes).Replace([string][char]0,'')
    if ($content -match $forbidden) { throw "Review sensitive content in $relative" }
    "$((Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash) $relative"
}
[IO.File]::WriteAllLines("$app/distribution.sha256", [string[]]$inventory)

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = "$app.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
Write-Output $zip
