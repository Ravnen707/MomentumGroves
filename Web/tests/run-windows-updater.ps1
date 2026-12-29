# Run with Windows PowerShell and the .NET 10 SDK. All injected faults live in disposable source copies.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$work = Join-Path ([IO.Path]::GetTempPath()) "mg-updater-$([guid]::NewGuid().ToString('N'))"
$source = "$work/source"
$profilePath = "$work/profile"
$stable = "$work/Web"
$workspace = "$stable.web-update"
[void][IO.Directory]::CreateDirectory($profilePath)
Write-Output $work
$publish = Get-Content "$root/Automation/Web/publish.ps1" -Raw
# Use the release input allowlist, package validation and inventory generator.
$prepare = $publish.Substring($publish.IndexOf('$dotnet ='), $publish.IndexOf('& $dotnet publish') - $publish.IndexOf('$dotnet ='))
$package = $publish.Substring($publish.IndexOf('& $dotnet publish')).Replace('$PSScriptRoot/', '$root/Automation/Web/')
$package = $package.Replace('CompressionLevel]::Optimal','CompressionLevel]::NoCompression')
. ([scriptblock]::Create($prepare))

$route = [guid]::NewGuid().ToString("N")
function Edit-FixtureSource([string]$relative, [string]$pattern, [string]$replacement) {
    $path = "$source/Web/src/$relative.cs"
    $original = [IO.File]::ReadAllText($path)
    $replacement = $replacement.Replace("/test/", "/$route/")
    $edited = [regex]::Replace($original, $pattern, [Text.RegularExpressions.MatchEvaluator]{param($match) $replacement})
    if ($edited -eq $original) { throw "Missing fixture hook $relative $pattern" }
    [IO.File]::WriteAllText($path, $edited)
}

Edit-FixtureSource Configuration/WindowsHost '(?s)var local = Environment.GetFolderPath.*?return Path.Combine\(local, folder, "Web"\);' 'return Environment.GetEnvironmentVariable("MG_TEST_PROFILE")!;'
Edit-FixtureSource Configuration/WindowsHost 'app.OpenBrowserOnStartup\(.*?;' 'app.MapGet("/test/update", () => app.Services.GetRequiredService<WebUpdateService>().Snapshot());
            app.MapPost("/test/{action}/{version}", (string action, string version) =>
                app.Services.GetRequiredService<WebUpdateService>().Start(action, version));
            app.MapPost("/test/stop", () => app.Lifetime.StopApplication());'
Edit-FixtureSource Service/WebReleaseSource 'var versions = new HashSet<Version>\(\);' 'if (Environment.GetEnvironmentVariable("MG_TEST_PROFILE") != null)
        {
            var current = WebInstaller.RunningVersion();
            var next = current.ToString() switch
            {
                "8.0" => new Version(8, 0, 1),
                "8.0.1" => new Version(8, 0, 10),
                _ => new Version(current.Major, current.Minor + 1)
            };
            return new WebRelease(next, 1, 0, "");
        }

        var versions = new HashSet<Version>();'
Edit-FixtureSource Service/WebReleaseSource 'var uri = new Uri\(Assets \+ release.AssetId\);' 'if (Environment.GetEnvironmentVariable("MG_TEST_PROFILE") != null)
        {
            using var input = File.OpenRead(Path.Combine(WindowsHost.GetProfilePath(), release.Version + ".zip"));
            await input.CopyToAsync(file, token);
            return;
        }

        var uri = new Uri(Assets + release.AssetId);'.Replace('WindowsHost.', 'MomentumGroves.Configuration.WindowsHost.')
Edit-FixtureSource Service/WebInstaller 'ShowFailure\(IntPtr.Zero, failure, .*?;' 'File.WriteAllText(Path.Combine(WindowsHost.GetProfilePath(), "failure"), stage);'
Edit-FixtureSource Service/WebInstaller 'MoveDirectory\(root, previous\);' 'var fault = File.ReadAllText(Path.Combine(WindowsHost.GetProfilePath(), "fault"));
        if (fault == "before")
        {
            throw new IOException();
        }

        MoveDirectory(root, previous);'
Edit-FixtureSource Service/WebInstaller 'MoveDirectory\(candidate, root\);' 'if (fault == "after")
            {
                throw new IOException();
            }

            if (fault == "kill")
            {
                Process.GetCurrentProcess().Kill();
                Thread.Sleep(Timeout.Infinite);
            }

            MoveDirectory(candidate, root);'
Edit-FixtureSource Service/WebInstaller 'File.Open\(Path.Combine\(workspace, AcknowledgedName\), FileMode.CreateNew\).Dispose\(\);' 'File.Open(Path.Combine(workspace, AcknowledgedName), FileMode.CreateNew).Dispose();
                    Thread.Sleep(700);'
Edit-FixtureSource Service/WebInstaller 'stage = "recovery copy cleanup";' 'stage = "recovery copy cleanup";
                using var locked = File.ReadAllText(Path.Combine(WindowsHost.GetProfilePath(), "fault")) == "lock"
                    ? File.Open(Path.Combine(Previous, "Windows.md"), FileMode.Open, FileAccess.Read, FileShare.None)
                    : null;'
Edit-FixtureSource Configuration/WindowsHost 'builder.Services.AddApplicationServices\(\);' 'builder.Services.AddApplicationServices();
            builder.Services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(root, "keys")));'
Edit-FixtureSource Configuration/WindowsHost 'using MomentumGroves.Helper;' 'using Microsoft.AspNetCore.DataProtection;
using MomentumGroves.Helper;'
foreach ($version in '8.0','8.0.1','8.0.10','8.1','8.2','8.3') {
    $app = "$work/app-$version"
    . ([scriptblock]::Create($package))
    Move-Item -LiteralPath "$app.zip" -Destination "$profilePath/$version.zip"
}


$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$origin = "http://127.0.0.1:$($listener.LocalEndpoint.Port)"
$listener.Stop()

[IO.File]::WriteAllText("$profilePath/fault", "")
[IO.File]::WriteAllText("$profilePath/personal", "unchanged")
Copy-Item -LiteralPath "$work/app-8.0" -Destination $stable -Recurse

function Start-Fixture {
    $launch = [Diagnostics.ProcessStartInfo]::new("$stable/MomentumGroves.exe")
    $launch.UseShellExecute = $false
    $launch.CreateNoWindow = $true
    $launch.WorkingDirectory = $stable
    foreach ($key in @($launch.EnvironmentVariables.Keys)) {
        if ($key -match '^(ASPNETCORE_|DOTNET_|KESTREL__|ConnectionStrings__|.*CONNSTR_|MobileSync__)') {
            $launch.EnvironmentVariables.Remove($key)
        }
    }
    $launch.EnvironmentVariables['MG_TEST_PROFILE'] = $profilePath
    $launch.EnvironmentVariables['WindowsHost__DesktopUrl'] = $origin
    $launch.EnvironmentVariables['Logging__LogLevel__Default'] = 'Warning'
    $launch.EnvironmentVariables['WebStorage'] = 'NewSQLite'
    $launch.EnvironmentVariables['LOCALAPPDATA'] = $profilePath
    $script:fixture = [Diagnostics.Process]::Start($launch)
}

function Wait-State([string]$version, [string]$state) {
    for ($attempt=0; $attempt -lt 240; $attempt++) {
        try {
            $result = Invoke-RestMethod "$origin/$route/update" -TimeoutSec 3
            if ($result.current -eq $version -and (!$state -or $result.state -eq $state)) { return $result }
        } catch { }
        Start-Sleep -Milliseconds 250
    }
    throw "Timeout $version $state $($result | ConvertTo-Json)"
}

function Invoke-UpdateCommand([string]$action, [string]$version) {
    if (!(Invoke-RestMethod "$origin/$route/$action/$version" -Method Post -TimeoutSec 5)) { throw "Rejected $action" }
}

function Install-Fixture([string]$current, [string]$next) {
    $status = Wait-State $current ''
    if ($status.state -eq 'idle') { Invoke-UpdateCommand check $next }
    $null = Wait-State $current available
    Invoke-UpdateCommand download $next
    $null = Wait-State $current ready
    if ($script:terminateHost) {
        $script:fixture.Kill()
        $script:fixture.WaitForExit()
        return
    }
    Invoke-UpdateCommand install $next
}

function Stop-Fixture {
    try { Invoke-RestMethod "$origin/$route/stop" -Method Post -TimeoutSec 3 } catch { }
    foreach ($process in Get-Process MomentumGroves -ErrorAction SilentlyContinue) {
        if ($process.Path -eq "$stable\MomentumGroves.exe".Replace('/','\') -and !$process.WaitForExit(10000)) { throw 'Shutdown timeout' }
    }
}

try {
    # A colliding workspace is never adopted or recursively removed.
    [void][IO.Directory]::CreateDirectory($workspace)
    [IO.File]::WriteAllText("$workspace/personal", "untouched")
    Start-Fixture
    $status = Wait-State '8.0' available
    if (!$status.recoveryRequired -or (Get-Content "$workspace/personal") -ne 'untouched') { throw 'Workspace collision' }
    Stop-Fixture
    [IO.Directory]::Move($workspace, "$work/collision")
    Start-Fixture
    $archives = 0
    foreach ($fault in 'host','before','after','kill') {
        [IO.File]::WriteAllText("$profilePath/fault", $fault)
        $script:terminateHost = $fault -eq 'host'
        Install-Fixture '8.0' '8.0.1'
        if ($fault -ne 'host') {
            for ($attempt=0; $attempt -lt 200; $attempt++) {
                if ((Test-Path "$profilePath/failure") -or ($fault -eq 'kill' -and (Test-Path "$workspace/previous"))) { break }
                Start-Sleep -Milliseconds 200
            }
            if ($attempt -eq 200) { throw "No worker failure $fault" }
            if ($fault -eq 'kill') {
                # No executable remains at the stable path. Exercise the documented offline restoration.
                if (Test-Path $stable) { throw 'Original did not move' }
                [IO.Directory]::Move("$workspace/previous", $stable)
            } else {
                $expected = if ($fault -eq 'before') { 'move original to previous' } else { 'move candidate to installation' }
                if ((Get-Content "$profilePath/failure") -ne $expected) { throw "Unexpected failure stage $fault" }
                Remove-Item -LiteralPath "$profilePath/failure"
            }
        }
        if (!(Test-Path "$workspace/candidate/MomentumGroves.exe") -or (Test-Path "$workspace/previous")) { throw "Lost recovery copy $fault" }
        Start-Fixture
        $status = Wait-State '8.0' ''
        $archives++
        if ($status.installationSeverity -ne 'info' -or (Test-Path $workspace) -or
            @(Get-ChildItem "$stable.web-recovery" -Directory -Filter '*.web-update').Count -ne $archives) { throw "Recovery failed $fault" }
        Write-Output "Recovered $fault"
    }
    [IO.File]::WriteAllText("$profilePath/fault", "")
    $current = '8.0'
    foreach ($target in '8.0.1','8.0.10','8.1','8.2','8.3') {
        if ($target -eq '8.1') {
            (Get-Item "$stable/MomentumGroves.exe").IsReadOnly = $true
            (Get-Item "$stable/distribution.sha256").IsReadOnly = $true
        }
        if ($target -eq '8.3') { [IO.File]::WriteAllText("$profilePath/fault", "lock") }
        Install-Fixture $current $target
        $status = Wait-State $target ''
        $current = $target
        if ($target -eq '8.3') {
            if ($status.installationSeverity -ne 'warning' -or !(Test-Path "$workspace/acknowledged") -or
                !(Test-Path "$workspace/retiring")) { throw 'Incorrect cleanup failure state' }
            if (Invoke-RestMethod "$origin/$route/acknowledge/$target" -Method Post -TimeoutSec 5) { throw 'Cleared a recovery warning' }
            Stop-Fixture
            [IO.File]::WriteAllText("$profilePath/fault", "")
            Start-Fixture
            $status = Wait-State $target ''
        }
        if ($status.installationSeverity -ne 'success' -or (Test-Path $workspace) -or
            (Get-Content "$profilePath/personal") -ne 'unchanged') { throw ($status | ConvertTo-Json) }
        if (Invoke-RestMethod "$origin/$route/acknowledge/0.0" -Method Post -TimeoutSec 5) { throw 'Accepted stale version' }
        Invoke-UpdateCommand 'acknowledge' $target
        if (Invoke-RestMethod "$origin/$route/acknowledge/$target" -Method Post -TimeoutSec 5) { throw 'Repeated installation notice' }
        $acknowledged = Invoke-RestMethod "$origin/$route/update" -TimeoutSec 5
        if ($acknowledged.installation -or $acknowledged.installationSeverity) { throw 'Installation notice still visible' }
        if ((Get-Content "$work/collision/personal") -ne 'untouched') { throw 'Unrelated data changed' }
        if ((Invoke-WebRequest $origin -UseBasicParsing).StatusCode -ne 200) { throw 'Server unavailable' }
        Write-Output "Verified $target"
    }
    Stop-Fixture
} finally {
    foreach ($process in Get-Process MomentumGroves -ErrorAction SilentlyContinue) {
        if ($process.Path -in @("$stable\MomentumGroves.exe".Replace('/','\'), "$workspace\worker\MomentumGroves.exe".Replace('/','\'))) {
            if (!$process.WaitForExit(3000)) {
                $process.Kill()
                $process.WaitForExit()
            }
        }
    }
}
$resolved = (Resolve-Path -LiteralPath $work).Path
if ($resolved -eq $work -and (Split-Path $resolved -Parent) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
    (Split-Path $resolved -Leaf) -match '^mg-updater-[0-9a-f]{32}$') {
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
