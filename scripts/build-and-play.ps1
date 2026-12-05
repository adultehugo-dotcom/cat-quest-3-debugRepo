param(
    [switch]$ForceRebuild,
    [switch]$SkipLaunch
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$NativeDir = Join-Path $RepoRoot 'native'
$GodotProjectDir = Join-Path $NativeDir 'Felingard.Godot'
$BuildDir = Join-Path $NativeDir 'build'
$ExePath = Join-Path $BuildDir 'LesChroniquesDeFelingard.exe'
$HashFile = Join-Path $BuildDir '.build-hash'

$ToolchainRoot = Join-Path $env:LOCALAPPDATA 'FelingardToolchain'
$DotnetDir = Join-Path $ToolchainRoot 'dotnet'
$GodotVersion = '4.4.1-stable'
$GodotTemplateDirName = '4.4.1.stable.mono'
$GodotDir = Join-Path $ToolchainRoot "godot-$GodotVersion-mono"
$TemplatesTargetDir = Join-Path $env:APPDATA "Godot\export_templates\$GodotTemplateDirName"

function Write-Step([string]$msg) {
    Write-Host "[Felingard] $msg" -ForegroundColor Cyan
}

function Expand-ZipFast([string]$zipPath, [string]$destDir) {
    if (Test-Path $destDir) {
        Remove-Item -Recurse -Force $destDir
    }
    New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $destDir)
}

function Get-SourceFingerprint {
    $sb = New-Object System.Text.StringBuilder
    $paths = @(
        (Join-Path $NativeDir 'Felingard.Core'),
        (Join-Path $GodotProjectDir 'scripts'),
        (Join-Path $GodotProjectDir 'shaders'),
        (Join-Path $GodotProjectDir 'data'),
        (Join-Path $GodotProjectDir 'scenes'),
        (Join-Path $GodotProjectDir 'project.godot'),
        (Join-Path $GodotProjectDir 'export_presets.cfg'),
        (Join-Path $GodotProjectDir 'Felingard.Godot.csproj')
    )

    foreach ($p in $paths) {
        if (-not (Test-Path $p)) { continue }
        $item = Get-Item $p
        if ($item.PSIsContainer) {
            Get-ChildItem -Path $p -Recurse -File |
                Where-Object { $_.FullName -notmatch '\\(bin|obj|\.godot)\\' } |
                Sort-Object FullName |
                ForEach-Object {
                    $rel = $_.FullName.Substring($RepoRoot.Length)
                    [void]$sb.AppendLine("$rel|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)")
                }
        } else {
            $rel = $item.FullName.Substring($RepoRoot.Length)
            [void]$sb.AppendLine("$rel|$($item.Length)|$($item.LastWriteTimeUtc.Ticks)")
        }
    }

    $assetsSrc = Join-Path $RepoRoot 'public\assets'
    if (Test-Path $assetsSrc) {
        $assetFiles = Get-ChildItem -Path $assetsSrc -Recurse -File
        if ($assetFiles) {
            $totalBytes = ($assetFiles | Measure-Object -Property Length -Sum).Sum
            [void]$sb.AppendLine("assets|$($assetFiles.Count)|$totalBytes")
        }
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($sb.ToString())
    return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '')
}

$currentHash = Get-SourceFingerprint
$previousHash = if (Test-Path $HashFile) { (Get-Content $HashFile -Raw).Trim() } else { '' }

if (-not $ForceRebuild -and (Test-Path $ExePath) -and ($currentHash -eq $previousHash)) {
    if (-not $SkipLaunch) {
        Write-Step "Aucune modification detectee - lancement immediat du jeu..."
        Start-Process -FilePath $ExePath -WorkingDirectory $BuildDir
    }
    exit 0
}

Write-Step "Mise a jour detectee - preparation de l'application native Windows..."
New-Item -ItemType Directory -Force -Path $ToolchainRoot | Out-Null
New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null

# 1. Ensure .NET 8 SDK (system or portable)
$dotnetExe = $null
$sysDotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($sysDotnet) {
    $sdks = & dotnet --list-sdks 2>$null
    if ($sdks -match '^8\.') {
        $dotnetExe = $sysDotnet.Source
    }
}
if (-not $dotnetExe) {
    $portableDotnet = Join-Path $DotnetDir 'dotnet.exe'
    if (-not (Test-Path $portableDotnet)) {
        Write-Step "Telechargement unique du SDK .NET 8 portable (aucune installation requise)..."
        $installScript = Join-Path $ToolchainRoot 'dotnet-install.ps1'
        Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installScript
        & powershell -NoProfile -ExecutionPolicy Bypass -File $installScript -Channel 8.0 -InstallDir $DotnetDir | Out-Null
    }
    $dotnetExe = $portableDotnet
    $env:DOTNET_ROOT = $DotnetDir
    $env:PATH = "$DotnetDir;$env:PATH"
}
Write-Step ".NET 8 pret : $dotnetExe"

# 2. Ensure portable Godot 4.4.1-stable (.NET)
$godotConsole = $null
if (Test-Path $GodotDir) {
    $godotConsole = Get-ChildItem -Path $GodotDir -Recurse -Filter '*console.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
}
if (-not $godotConsole) {
    Write-Step "Telechargement unique du moteur portable Godot $GodotVersion (.NET)..."
    $godotZip = Join-Path $ToolchainRoot "Godot_v${GodotVersion}_mono_win64.zip"
    $godotUrl = "https://github.com/godotengine/godot/releases/download/${GodotVersion}/Godot_v${GodotVersion}_mono_win64.zip"
    Invoke-WebRequest -Uri $godotUrl -OutFile $godotZip
    Write-Step "Extraction du moteur portable Godot..."
    Expand-ZipFast -zipPath $godotZip -destDir $GodotDir
    Remove-Item $godotZip -Force -ErrorAction SilentlyContinue
    $godotConsole = Get-ChildItem -Path $GodotDir -Recurse -Filter '*console.exe' | Select-Object -First 1
}
if (-not $godotConsole) {
    throw "Impossible de localiser l'executable Godot dans $GodotDir"
}
Write-Step "Moteur portable pret : $($godotConsole.Name)"

# 3. Ensure Godot 4.4.1-stable Mono export templates
$windowsTemplate = Join-Path $TemplatesTargetDir 'windows_release_x86_64.exe'
if (-not (Test-Path $windowsTemplate)) {
    Write-Step "Telechargement unique des modeles d'export Windows (Godot $GodotVersion, ~900 Mo)..."
    $tplZip = Join-Path $ToolchainRoot "godot_templates_${GodotVersion}.zip"
    $tplExtract = Join-Path $ToolchainRoot "godot_templates_extract"
    $tplUrl = "https://github.com/godotengine/godot/releases/download/${GodotVersion}/Godot_v${GodotVersion}_mono_export_templates.tpz"
    Invoke-WebRequest -Uri $tplUrl -OutFile $tplZip
    Write-Step "Extraction des modeles d'export Windows..."
    Expand-ZipFast -zipPath $tplZip -destDir $tplExtract
    New-Item -ItemType Directory -Force -Path $TemplatesTargetDir | Out-Null
    $inner = Join-Path $tplExtract 'templates'
    if (Test-Path $inner) {
        Copy-Item -Path (Join-Path $inner '*') -Destination $TemplatesTargetDir -Recurse -Force
    } else {
        Copy-Item -Path (Join-Path $tplExtract '*') -Destination $TemplatesTargetDir -Recurse -Force
    }
    Remove-Item $tplZip -Force -ErrorAction SilentlyContinue
    Remove-Item $tplExtract -Recurse -Force -ErrorAction SilentlyContinue
}

# 4. Sync game assets from public/assets into native/Felingard.Godot/assets (incremental mirror)
$assetsSrc = Join-Path $RepoRoot 'public\assets'
$assetsDst = Join-Path $GodotProjectDir 'assets'
if (Test-Path $assetsSrc) {
    Write-Step "Synchronisation incrementale des assets (audio, 3D, sprites)..."
    & robocopy $assetsSrc $assetsDst /MIR /NFL /NDL /NJH /NJS /NC /NS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "Echec de la synchronisation des assets (robocopy exit code $LASTEXITCODE)"
    }
}

# 5. Build C# project
Write-Step "Compilation du moteur C# (Felingard.Core + Felingard.Godot)..."
& $dotnetExe build (Join-Path $GodotProjectDir 'Felingard.Godot.csproj') -c Release --nologo
if ($LASTEXITCODE -ne 0) {
    throw "Echec de la compilation C# (exit code $LASTEXITCODE)"
}

# 6. Import resources headlessly
Write-Step "Importation des ressources du jeu..."
& $godotConsole.FullName --headless --path $GodotProjectDir --import --quit
if ($LASTEXITCODE -ne 0) {
    Write-Warning "Godot --import a retourne le code $LASTEXITCODE (poursuite de l'export)..."
}

# 7. Export standalone Windows executable
Write-Step "Creation de l'application autonome LesChroniquesDeFelingard.exe..."
& $godotConsole.FullName --headless --path $GodotProjectDir --export-release "Windows Desktop" $ExePath
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $ExePath)) {
    throw "Echec de l'export de l'application Windows."
}

Set-Content -Path $HashFile -Value $currentHash -NoNewline
Write-Step "Application prete : $ExePath"

if (-not $SkipLaunch) {
    Write-Step "Lancement de Les Chroniques de Felingard..."
    Start-Process -FilePath $ExePath -WorkingDirectory $BuildDir
}

