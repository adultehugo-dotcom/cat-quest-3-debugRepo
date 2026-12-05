param(
    [switch]$ForceRebuild,
    [switch]$SkipLaunch
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$NativeDir = Join-Path $RepoRoot 'native'
$GodotProjectDir = Join-Path $NativeDir 'Felingard.Godot'
$GodotSlnPath = Join-Path $GodotProjectDir 'Felingard.Godot.sln'
$BuildDir = Join-Path $NativeDir 'build'
$ExePath = Join-Path $BuildDir 'LesChroniquesDeFelingard.exe'
$PckPath = Join-Path $BuildDir 'LesChroniquesDeFelingard.pck'
$HashFile = Join-Path $BuildDir '.build-hash'
$LogFile = Join-Path $BuildDir 'last-build.log'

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

function Invoke-NativeStep {
    param(
        [string]$Label,
        [string]$FilePath,
        [string[]]$Arguments,
        [string]$WorkingDirectory = $RepoRoot,
        [bool]$AllowNonZero = $false
    )

    $quotedArgs = ($Arguments | ForEach-Object {
        if ($_ -match '[\s"()]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '

    Add-Content -Path $LogFile -Value ("`n=== $Label ===`n> `"$FilePath`" $quotedArgs`n") -Encoding UTF8

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FilePath
    $psi.Arguments = $quotedArgs
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $psi.CreateNoWindow = $true

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()

    $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
    $stderrTask = $proc.StandardError.ReadToEndAsync()
    $proc.WaitForExit()

    $stdoutText = $stdoutTask.Result
    $stderrText = $stderrTask.Result

    if ($stdoutText) { Add-Content -Path $LogFile -Value $stdoutText -Encoding UTF8 }
    if ($stderrText) { Add-Content -Path $LogFile -Value $stderrText -Encoding UTF8 }

    if ($proc.ExitCode -ne 0 -and -not $AllowNonZero) {
        Write-Host ""
        Write-Host "[ERREUR] Echec de l'etape : $Label (code $($proc.ExitCode))" -ForegroundColor Red
        $combined = ($stdoutText + "`n" + $stderrText) -split "`r?`n"
        $errLines = $combined | Where-Object { $_ -match 'error CS|error MSB|ERROR:|SCRIPT ERROR|Invalid renderer|Failed|Echec' } | Select-Object -First 25
        if ($errLines) {
            foreach ($line in $errLines) {
                Write-Host "  $line" -ForegroundColor Yellow
            }
        } else {
            $tailLines = $combined | Where-Object { $_.Trim().Length -gt 0 } | Select-Object -Last 20
            foreach ($line in $tailLines) {
                Write-Host "  $line" -ForegroundColor Yellow
            }
        }
        Write-Host ""
        Write-Host "Journal complet : $LogFile" -ForegroundColor DarkGray
        throw "Echec de l'etape : $Label (exit code $($proc.ExitCode))"
    }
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
        (Join-Path $GodotProjectDir 'Felingard.Godot.csproj'),
        (Join-Path $GodotProjectDir 'Felingard.Godot.sln')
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
        $assetFiles = Get-ChildItem -Path $assetsSrc -Recurse -File |
            Where-Object { $_.FullName -notmatch '\\aistudio\\' -and $_.Extension -notin @('.md', '.txt') }
        if ($assetFiles) {
            $totalBytes = ($assetFiles | Measure-Object -Property Length -Sum).Sum
            [void]$sb.AppendLine("assets|$($assetFiles.Count)|$totalBytes")
        }
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($sb.ToString())
    return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '')
}

function Test-ExportComplete {
    if (-not (Test-Path $ExePath)) { return $false }
    if (-not (Test-Path $PckPath)) { return $false }
    $dll = Get-ChildItem -Path $BuildDir -Recurse -Filter 'Felingard.Godot.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
    return ($null -ne $dll)
}

$currentHash = Get-SourceFingerprint
$previousHash = if (Test-Path $HashFile) { (Get-Content $HashFile -Raw).Trim() } else { '' }

if (-not $ForceRebuild -and (Test-ExportComplete) -and ($currentHash -eq $previousHash)) {
    if (-not $SkipLaunch) {
        Write-Step "Aucune modification detectee - lancement immediat du jeu..."
        Start-Process -FilePath $ExePath -WorkingDirectory $BuildDir
    }
    exit 0
}

Write-Step "Mise a jour detectee - preparation de l'application native Windows..."
New-Item -ItemType Directory -Force -Path $ToolchainRoot | Out-Null
New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null
Set-Content -Path $LogFile -Value "Felingard Native Build Log - $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" -Encoding UTF8

# Stop any running instance so Windows releases file handles cleanly before export
$running = Get-Process -Name 'LesChroniquesDeFelingard' -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
}

# 1. Ensure .NET 8 SDK (system or portable)
$dotnetExe = $null
$sysDotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($sysDotnet) {
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $sdks = & dotnet --list-sdks 2>$null
    $ErrorActionPreference = $prevEap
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
        Invoke-NativeStep -Label 'Install .NET 8 portable' -FilePath 'powershell.exe' -Arguments @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $installScript,
            '-Channel', '8.0', '-InstallDir', $DotnetDir
        )
    }
    $dotnetExe = $portableDotnet
}
$dotnetRootDir = Split-Path -Parent $dotnetExe
$env:DOTNET_ROOT = $dotnetRootDir
$env:PATH = "$dotnetRootDir;$env:PATH"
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

# 4. Sync game assets incrementally (excluding non-game docs and preserving Godot .import files)
$assetsSrc = Join-Path $RepoRoot 'public\assets'
$assetsDst = Join-Path $GodotProjectDir 'assets'
if (Test-Path $assetsSrc) {
    Write-Step "Synchronisation incrementale des assets (audio, 3D, sprites)..."
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & robocopy $assetsSrc $assetsDst /MIR /XD aistudio /XF *.import *.md *.txt /NFL /NDL /NJH /NJS /NC /NS /NP | Out-Null
    $rc = $LASTEXITCODE
    $ErrorActionPreference = $prevEap
    if ($rc -ge 8) {
        throw "Echec de la synchronisation des assets (robocopy exit code $rc)"
    }
}

# 5. Restore & compile C# solution in Godot's ExportRelease configuration
Write-Step "Compilation du moteur C# (Felingard.Core + Felingard.Godot)..."
Invoke-NativeStep -Label 'Restauration NuGet (.NET)' -FilePath $dotnetExe -Arguments @(
    'restore', $GodotSlnPath, '--nologo'
) -WorkingDirectory $GodotProjectDir

Invoke-NativeStep -Label 'Compilation C# (ExportRelease)' -FilePath $dotnetExe -Arguments @(
    'build', $GodotSlnPath, '-c', 'ExportRelease', '--no-restore', '--nologo'
) -WorkingDirectory $GodotProjectDir

# 6. Import resources headlessly (Godot 4.4 --headless automatically uses headless mode without driver mismatch)
Write-Step "Importation des ressources du jeu (rapide apres le 1er lancement)..."
Invoke-NativeStep -Label 'Importation ressources Godot' -FilePath $godotConsole.FullName -Arguments @(
    '--headless', '--path', $GodotProjectDir, '--import'
) -WorkingDirectory $GodotProjectDir -AllowNonZero $true

# 7. Export standalone Windows executable
Write-Step "Creation de l'application autonome LesChroniquesDeFelingard.exe..."
Invoke-NativeStep -Label 'Export Windows Desktop' -FilePath $godotConsole.FullName -Arguments @(
    '--headless', '--path', $GodotProjectDir,
    '--export-release', 'Windows Desktop', $ExePath
) -WorkingDirectory $GodotProjectDir

if (-not (Test-ExportComplete)) {
    Write-Host "[ERREUR] L'export semble incomplet (.exe, .pck ou DLL .NET manquant). Consultez : $LogFile" -ForegroundColor Red
    throw "Export Windows incomplet dans $BuildDir"
}

Set-Content -Path $HashFile -Value $currentHash -NoNewline
Write-Step "Application prete : $ExePath"

if (-not $SkipLaunch) {
    Write-Step "Lancement de Les Chroniques de Felingard..."
    Start-Process -FilePath $ExePath -WorkingDirectory $BuildDir
}
