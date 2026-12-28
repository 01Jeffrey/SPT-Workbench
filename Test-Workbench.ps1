# Requires PowerShell 7 and .NET 10 SDK. The test host never receives the live game path.
param([Parameter(Mandatory)][string]$GameRoot, [string]$Package,
      [ValidateRange(0, 2147483647)][int]$ProfileIndex = 0)
$ErrorActionPreference = 'Stop'
$source = Join-Path (Resolve-Path -LiteralPath $GameRoot).Path 'SPT_Runtime'
$profile = Get-ChildItem -LiteralPath (Join-Path $source 'user\profiles') -File -Filter '*.json' |
    Select-Object -Index $ProfileIndex
if (-not $profile) { throw "No PMC profile at index $ProfileIndex (zero-based)." }
$parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$work = Join-Path $parent ('SPT-Workbench-Test-' + [guid]::NewGuid().ToString('N'))
$target = Join-Path $work 'SPT_Runtime'
$run = Join-Path $work 'run'
try {
    foreach ($dir in @('user\profiles','user\mods','SPT_Data\database\bots\types',
            'SPT_Data\database\locales\global','SPT_Data\database\traders',
            'SPT_Data\database\templates','SPT_Data\database\hideout','SPT_Data\database\season','SPT_Data\configs',
            'SPT_Data\images\trader\avatar','SPT_Data\images\handbook')) {
        New-Item -Type Directory -Force -Path (Join-Path $target $dir) | Out-Null
    }
    foreach ($relative in @('SPT.Server.dll','SPTarkov.Server.Core.dll','SPT_Data\checks.dat',
            'SPT_Data\configs\quest.json','SPT_Data\configs\location.json','SPT_Data\configs\insurance.json',
            'SPT_Data\configs\hideout.json','SPT_Data\configs\inraid.json','SPT_Data\configs\lostondeath.json',
            'SPT_Data\configs\ragfair.json','SPT_Data\database\globals.json',
            'SPT_Data\database\locales\global\ch.json','SPT_Data\database\locales\global\en.json',
            'SPT_Data\database\locales\languages.json','SPT_Data\database\templates\items.json',
            'SPT_Data\database\templates\prestige.json','SPT_Data\database\templates\achievements.json',
            'SPT_Data\database\templates\customAchievements.json','SPT_Data\database\templates\endings.json',
            'SPT_Data\database\season\battlePass.json','SPT_Data\database\templates\leagueRanks.json',
            'SPT_Data\database\templates\customization.json','SPT_Data\database\templates\customisationStorage.json',
            'SPT_Data\database\templates\quests.json','SPT_Data\database\templates\handbook.json',
            'SPT_Data\database\hideout\areas.json','SPT_Data\database\hideout\production.json',
            'SPT_Data\database\hideout\customisation.json')) {
        Copy-Item -LiteralPath (Join-Path $source $relative) -Destination (Join-Path $target $relative)
    }
    foreach ($loc in Get-ChildItem "$source\SPT_Data\database\locations" -Directory) {
        $baseFile = Join-Path $loc.FullName 'base.json'
        if (Test-Path -LiteralPath $baseFile) {
            $dest = New-Item -ItemType Directory -Force -Path "$target\SPT_Data\database\locations\$($loc.Name)"
            Copy-Item -LiteralPath $baseFile -Destination (Join-Path $dest.FullName 'base.json')
        }
    }
    Copy-Item -LiteralPath $profile.FullName -Destination "$target\user\profiles\sample.json"
    foreach ($folder in @('achievement','prestige','prestige\reward\small','battle-pass','league\rank')) {
        $srcImages = Join-Path $source "SPT_Data\images\$folder"
        if (Test-Path -LiteralPath $srcImages) {
            $images = New-Item -ItemType Directory -Force -Path "$target\SPT_Data\images\$folder"
            Get-ChildItem -LiteralPath $srcImages -File -Filter '*.png' | Copy-Item -Destination $images.FullName
        }
    }
    Copy-Item "$source\SPT_Data\database\bots\types\*.json" -Destination "$target\SPT_Data\database\bots\types"
    foreach ($trader in Get-ChildItem "$source\SPT_Data\database\traders" -Directory) {
        $dest = New-Item -ItemType Directory -Path "$target\SPT_Data\database\traders\$($trader.Name)"
        Get-ChildItem -LiteralPath $trader.FullName -File | Where-Object Name -In 'base.json','suits.json' |
            Copy-Item -Destination $dest.FullName
    }
    New-Item -Type File -Path "$target\Server.exe","$work\.workbench-test-copy" | Out-Null
    dotnet publish "$PSScriptRoot\Workbench.Tests\Workbench.Tests.csproj" -c Release -o $run
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    if ($Package) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $pkgDir = Join-Path $work 'release'
        [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Package).Path, $pkgDir)
        $release = Join-Path $pkgDir 'SPT综合修改器'
        if (!(Test-Path -LiteralPath "$release\SPT-Workbench.dll") -or
            (Test-Path -LiteralPath "$release\AppSettings.json")) { throw 'Unexpected release contents.' }
        Get-ChildItem -LiteralPath $release -Force | Copy-Item -Destination $run -Force -Recurse
        Write-Host 'Testing packaged workbench assemblies.'
    }
    & "$run\Workbench.Tests.exe" $work
    if ($LASTEXITCODE -ne 0) { throw 'Integration test failed.' }
}
finally {
    if (Test-Path -LiteralPath $work) {
        $resolved = (Resolve-Path -LiteralPath $work).Path
        if ($resolved -ne $work -or [IO.Path]::GetDirectoryName($resolved) -ne $parent.TrimEnd('\','/') -or
            [IO.Path]::GetFileName($resolved) -notmatch '^SPT-Workbench-Test-[a-f0-9]{32}$') {
            throw "Unexpected test directory $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
