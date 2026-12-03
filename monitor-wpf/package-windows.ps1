# Run from monitor-wpf so global.json selects the approved SDK.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location $PSScriptRoot
$artifacts = Join-Path $PSScriptRoot 'artifacts'
# Start clean: stale output must never become a delivery.
if (Test-Path $artifacts) { Remove-Item $artifacts -Recurse -Force }
$diagnostics = New-Item -ItemType Directory -Path "$artifacts/diagnostics" -Force
Start-Transcript -Path "$diagnostics/build.log"
try {
    function Invoke-Dotnet {
        param([string[]]$Arguments)
        & dotnet @Arguments
        if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments -join ' ') failed: exit $LASTEXITCODE" }
    }
    Invoke-Dotnet -Arguments @('--info')
    $sdk = & dotnet --version
    if ($LASTEXITCODE -ne 0) { throw 'Cannot determine SDK version' }
    $sdk | Set-Content "$diagnostics/sdk.txt"
    $commit = & git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot determine built commit' }
    Invoke-Dotnet -Arguments @('restore', 'Monitor.sln', "-bl:$diagnostics/restore.binlog")
    Invoke-Dotnet -Arguments @('build', 'Monitor.sln', '-c', 'Release', '--no-restore', "-bl:$diagnostics/build.binlog")
    Invoke-Dotnet -Arguments @('test', 'Monitor.sln', '-c', 'Release', '--no-build', '--no-restore', '--logger', 'trx;LogFileName=monitor.trx', '--results-directory', "$diagnostics/tests", "-bl:$diagnostics/test.binlog")
    $trxPath = "$diagnostics/tests/monitor.trx"
    if (!(Test-Path $trxPath -PathType Leaf)) { throw 'Missing TRX report' }
    [xml]$trx = Get-Content $trxPath -Raw
    $counters = $trx.SelectSingleNode("//*[local-name()='Counters']")
    if ($null -eq $counters -or [int]$counters.total -lt 135 -or
        [int]$counters.passed -ne [int]$counters.total) {
        throw 'Expected at least 135 tests, all passed without skipped cases'
    }
    $publish = "$artifacts/publish/win-x64"
    # RID-specific restore is intentionally performed by publish.
    Invoke-Dotnet -Arguments @('publish', 'Monitor.Wpf/Monitor.Wpf.csproj', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=false', '-p:PublishTrimmed=false', '-p:PublishAot=false', "-p:SourceRevisionId=$commit", '-o', $publish, "-bl:$diagnostics/publish.binlog")
    # Runtime-pack notices may not be copied by publish. Preserve each resolved
    # pack's own notices, without substituting the SDK's license for the Runtime.
    $packsJson = & dotnet msbuild 'Monitor.Wpf/Monitor.Wpf.csproj' '-nologo' '-verbosity:quiet' '-target:ResolveFrameworkReferences' '-p:RuntimeIdentifier=win-x64' '-p:SelfContained=true' '-getItem:ResolvedRuntimePack'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Runtime pack notices' }
    $packsJson | Set-Content "$diagnostics/runtime-packs.json"
    $packs = ($packsJson -join "`n" | ConvertFrom-Json).Items.ResolvedRuntimePack
    if (@($packs).Count -lt 2) { throw 'Expected .NET and WindowsDesktop Runtime packs' }
    $noticeTotal = 0
    foreach ($pack in $packs) {
        $noticeDir = New-Item -ItemType Directory -Path "$publish/licenses/$($pack.NuGetPackageId)/$($pack.NuGetPackageVersion)" -Force
        $licenses = @(Get-ChildItem $pack.PackageDirectory -File -Filter 'LICENSE*')
        if ($licenses.Count -eq 0) { throw "Missing LICENSE* in $($pack.PackageDirectory)" }
        $licenses | Copy-Item -Destination $noticeDir
        # The .NET Runtime pack ships THIRD-PARTY-NOTICES.TXT; the WindowsDesktop pack ships LICENSE only.
        $notices = @(Get-ChildItem $pack.PackageDirectory -File | Where-Object { $_.Name -like 'THIRD-PARTY-NOTICES*' -or $_.Name -like 'ThirdPartyNotices*' })
        $notices | Copy-Item -Destination $noticeDir
        $noticeTotal += $notices.Count
    }
    if ($noticeTotal -eq 0) { throw 'No third-party notices found in any Runtime pack' }
    Copy-Item 'DEPLOYMENT.md' "$publish/DEPLOYMENT.md"
    $version = [ordered]@{
        builtCommit = $commit.Trim()
        prHeadCommit = $env:PR_HEAD_SHA
        sdk = $sdk.Trim()
        targetFramework = 'net10.0-windows'
        runtimeIdentifier = 'win-x64'
        targetOS = 'Windows 11 x64'
        selfContained = $true
        signed = $false
        ciRunId = $env:GITHUB_RUN_ID
        ciRunAttempt = $env:GITHUB_RUN_ATTEMPT
        ciRunUrl = "$env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY/actions/runs/$env:GITHUB_RUN_ID"
    }
    $version | ConvertTo-Json | Set-Content "$publish/build-info.json" -Encoding utf8
    $required = @('Monitor.Wpf.exe', 'Monitor.Wpf.dll', 'Monitor.Common.dll',
        'Monitor.Wpf.deps.json', 'Monitor.Wpf.runtimeconfig.json', 'coreclr.dll',
        'hostfxr.dll', 'hostpolicy.dll', 'System.Private.CoreLib.dll',
        'PresentationFramework.dll', 'PresentationCore.dll', 'WindowsBase.dll',
        'wpfgfx_cor3.dll',
        'DEPLOYMENT.md', 'build-info.json')
    foreach ($file in $required) {
        if (!(Test-Path "$publish/$file" -PathType Leaf)) { throw "Missing publish file: $file" }
    }
    $runtime = Get-Content "$publish/Monitor.Wpf.runtimeconfig.json" -Raw | ConvertFrom-Json
    if (!$runtime.runtimeOptions.includedFrameworks) { throw 'Runtime is not self-contained' }
    # Verify the linked logo actually exists inside the compiled WPF resources.
    $assembly = [Reflection.Assembly]::LoadFile("$publish/Monitor.Wpf.dll")
    $stream = $assembly.GetManifestResourceStream('Monitor.Wpf.g.resources')
    if ($null -eq $stream) { throw 'Missing WPF resources' }
    $reader = [Resources.ResourceReader]::new($stream)
    try {
        $keys = @($reader.GetEnumerator() | ForEach-Object { $_.Key })
        if ('assets/foxlink_logo.png' -notin $keys) { throw 'Missing embedded logo' }
    } finally { $reader.Dispose(); $stream.Dispose() }
    if (Get-ChildItem $publish -Recurse -File | Where-Object { $_.Name -match '(?i)(testhost|xunit|settings\.json|\.py$|\.trx$)' }) {
        throw 'Unexpected test, personal settings or Python output in publish'
    }
    $delivery = New-Item -ItemType Directory -Path "$artifacts/delivery" -Force
    $name = "MonitorWpf-net10-win-x64-$($commit.Trim())-sdk$($sdk.Trim())-run$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT.zip"
    $zip = Join-Path $delivery $name
    Compress-Archive -Path "$publish/*" -DestinationPath $zip
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $entries = @($archive.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        foreach ($file in Get-ChildItem $publish -Recurse -File) {
            $relative = [IO.Path]::GetRelativePath($publish, $file.FullName).Replace('\', '/')
            if ($relative -notin $entries) { throw "ZIP missing: $relative" }
        }
        $entries | Set-Content "$diagnostics/zip-contents.txt"
    } finally { $archive.Dispose() }
    Get-FileHash $zip -Algorithm SHA256 | Format-List | Out-File "$diagnostics/zip-sha256.txt"
} finally {
    Stop-Transcript
}
