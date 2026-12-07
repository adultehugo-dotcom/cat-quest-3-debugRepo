param(
    [switch]$ForceRebuild,
    [switch]$SkipLaunch,
    [ValidateSet('auto', 'forward_plus', 'gl_compatibility')]
    [string]$Renderer = 'auto',
    [switch]$BenchmarkRenderer,
    [switch]$TestClothRig
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'

$RepoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$NativeDir = Join-Path $RepoRoot 'native'
$GodotProjectDir = Join-Path $NativeDir 'Felingard.Godot'
$CoreProjectPath = Join-Path (Join-Path $NativeDir 'Felingard.Core') 'Felingard.Core.csproj'
$GodotSlnPath = Join-Path $GodotProjectDir 'Felingard.Godot.sln'
$BuildDir = Join-Path $NativeDir 'build'
$ExePath = Join-Path $BuildDir 'LesChroniquesDeFelingard.exe'
$PckPath = Join-Path $BuildDir 'LesChroniquesDeFelingard.pck'
$HashFile = Join-Path $BuildDir '.build-hash'
$LogFile = Join-Path $BuildDir 'last-build.log'

$ToolchainRoot = Join-Path $env:LOCALAPPDATA 'FelingardToolchain'
$AssetsCacheDir = Join-Path $ToolchainRoot 'assets-cache'
$RealisticWebCacheDir = Join-Path $ToolchainRoot 'realistic-web-cache'
$DotnetDir = Join-Path $ToolchainRoot 'dotnet'
$GodotVersion = '4.4.1-stable'
$GodotTemplateDirName = '4.4.1.stable.mono'
$GodotDir = Join-Path $ToolchainRoot "godot-$GodotVersion-mono"
$TemplatesTargetDir = Join-Path $env:APPDATA "Godot\export_templates\$GodotTemplateDirName"

Add-Type -AssemblyName System.IO.Compression.FileSystem

function Write-Step([string]$msg) {
    Write-Host "[Felingard] $msg" -ForegroundColor Cyan
}

function Download-FileFast([string]$url, [string]$outFile) {
    $parent = Split-Path -Parent $outFile
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
    }
    $partFile = "$outFile.part"
    Remove-Item -LiteralPath $partFile -Force -ErrorAction SilentlyContinue
    $wc = New-Object System.Net.WebClient
    $wc.Headers.Add('User-Agent', 'FelingardNativeLauncher')
    try {
        $wc.DownloadFile($url, $partFile)
        if (-not (Test-Path -LiteralPath $partFile) -or (Get-Item -LiteralPath $partFile).Length -le 0) {
            throw "Fichier telecharge vide depuis $url"
        }
        Move-Item -LiteralPath $partFile -Destination $outFile -Force
    } catch {
        Remove-Item -LiteralPath $partFile -Force -ErrorAction SilentlyContinue
        throw
    } finally {
        $wc.Dispose()
    }
}

function Expand-ZipFast([string]$zipPath, [string]$destDir) {
    if (-not (Test-Path -LiteralPath $zipPath)) {
        throw "Archive introuvable : $zipPath"
    }
    $testZip = $null
    try {
        $testZip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
        if ($testZip.Entries.Count -eq 0) {
            throw "Archive ZIP vide : $zipPath"
        }
    } finally {
        if ($testZip) { $testZip.Dispose() }
    }

    if (Test-Path -LiteralPath $destDir) {
        Remove-Item -LiteralPath $destDir -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    try {
        [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $destDir)
    } catch {
        Remove-Item -LiteralPath $destDir -Recurse -Force -ErrorAction SilentlyContinue
        throw
    }
}

function Test-AssetsReady([string]$dir) {
    if (-not $dir -or -not (Test-Path -LiteralPath $dir)) { return $false }
    $req = @('models', 'textures', 'characters', 'audio', 'icons', 'vfx')
    foreach ($sub in $req) {
        if (-not (Test-Path -LiteralPath (Join-Path $dir $sub))) { return $false }
    }
    $heroSheet = Join-Path $dir 'characters\hero_base_idle_sheet.png'
    return (Test-Path -LiteralPath $heroSheet)
}

function Sync-AssetTree([string]$src, [string]$dst) {
    $srcClean = $src.TrimEnd('\')
    $dstClean = $dst.TrimEnd('\')
    New-Item -ItemType Directory -Force -Path $dstClean | Out-Null
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & robocopy $srcClean $dstClean /E /XO /R:3 /W:1 /XD aistudio /XF *.import *.md *.txt .gitkeep /NFL /NDL /NJH /NJS /NC /NS /NP | Out-Null
    $rc = $LASTEXITCODE
    $ErrorActionPreference = $prevEap
    if ($rc -ge 8) {
        throw "Echec de la copie des assets depuis $srcClean (robocopy exit code $rc)"
    }
}

function Extract-AssetsFromZip([string]$zipPath, [string]$dstDir) {
    if (-not (Test-Path $zipPath)) { return $false }
    $zip = $null
    try {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
        $marker = 'characters/hero_base_idle_sheet.png'
        $prefix = $null
        foreach ($entry in $zip.Entries) {
            $norm = $entry.FullName.Replace('\', '/')
            if ($norm.ToLowerInvariant().EndsWith('/' + $marker) -or $norm.ToLowerInvariant() -eq $marker) {
                $prefix = $norm.Substring(0, $norm.Length - $marker.Length)
                break
            }
        }
        if ($null -eq $prefix) { return $false }

        $prefixLower = $prefix.ToLowerInvariant()
        New-Item -ItemType Directory -Force -Path $dstDir | Out-Null
        $extracted = 0
        foreach ($entry in $zip.Entries) {
            if ([string]::IsNullOrEmpty($entry.Name)) { continue }
            $norm = $entry.FullName.Replace('\', '/')
            if (-not $norm.ToLowerInvariant().StartsWith($prefixLower)) { continue }
            $rel = $norm.Substring($prefix.Length)
            if ([string]::IsNullOrEmpty($rel)) { continue }
            $relLower = $rel.ToLowerInvariant()
            if ($relLower.StartsWith('aistudio/') -or $relLower.Contains('/aistudio/')) { continue }
            if ($relLower.EndsWith('.md') -or $relLower.EndsWith('.txt') -or $relLower.EndsWith('.import') -or $relLower.EndsWith('.gitkeep')) { continue }

            $outFile = Join-Path $dstDir ($rel.Replace('/', '\'))
            $outParent = Split-Path -Parent $outFile
            if ($outParent -and -not (Test-Path $outParent)) {
                New-Item -ItemType Directory -Force -Path $outParent | Out-Null
            }
            if (-not (Test-Path -LiteralPath $outFile)) {
                [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $outFile, $true)
            }
            $extracted++
        }
        return ($extracted -gt 50 -and (Test-AssetsReady $dstDir))
    } catch {
        return $false
    } finally {
        if ($zip) { $zip.Dispose() }
    }
}

function Try-RestoreAssetsFromGitHistory([string]$dstDir) {
    if (-not (Test-Path (Join-Path $RepoRoot '.git'))) { return $false }
    $gitCmd = Get-Command git -ErrorAction SilentlyContinue
    if (-not $gitCmd) { return $false }

    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        foreach ($pathSpec in @('native/Felingard.Godot/assets/characters/hero_base_idle_sheet.png', 'public/assets/characters/hero_base_idle_sheet.png')) {
            $sha = (& git -C $RepoRoot log --all -n 1 --format=%H -- $pathSpec 2>$null | Select-Object -First 1)
            if (-not $sha) { continue }
            $sha = $sha.Trim()
            if ($sha.Length -lt 7) { continue }
            $parentSha = (& git -C $RepoRoot rev-parse "${sha}^" 2>$null | Select-Object -First 1)
            $treePath = if ($pathSpec.StartsWith('native/')) { 'native/Felingard.Godot/assets' } else { 'public/assets' }
            foreach ($candSha in @($sha, $parentSha)) {
                if (-not $candSha) { continue }
                $candSha = $candSha.Trim()
                $tmpZip = Join-Path $ToolchainRoot 'git-assets-restore.zip'
                & git -C $RepoRoot archive --format=zip -o $tmpZip $candSha $treePath 2>$null
                if ($LASTEXITCODE -eq 0 -and (Extract-AssetsFromZip -zipPath $tmpZip -dstDir $dstDir)) {
                    Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue
                    return $true
                }
                Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue
            }
        }
    } finally {
        $ErrorActionPreference = $prevEap
    }
    return $false
}

function Try-RestoreAssetsFromGitHubUrl([string]$repoUrl, [string]$dstDir) {
    if ($repoUrl -notmatch 'github\.com[:/]([^/\s]+)/([^/\s.#?]+)') { return $false }
    $owner = $Matches[1]
    $repo = $Matches[2] -replace '\.git$', ''
    $headers = @{ 'User-Agent' = 'FelingardNativeLauncher' }

    Write-Step "Recherche des assets dans l'historique GitHub ($owner/$repo)..."
    $candidateShas = New-Object System.Collections.Generic.List[string]
    foreach ($assetPath in @('native/Felingard.Godot/assets', 'public/assets')) {
        try {
            $apiUrl = "https://api.github.com/repos/$owner/$repo/commits?path=$assetPath&per_page=8"
            $commits = Invoke-RestMethod -Uri $apiUrl -Headers $headers -UseBasicParsing
            foreach ($c in $commits) {
                if ($c.parents -and $c.parents.Count -gt 0 -and $c.parents[0].sha) {
                    if (-not $candidateShas.Contains($c.parents[0].sha)) { $candidateShas.Add($c.parents[0].sha) }
                }
                if ($c.sha -and -not $candidateShas.Contains($c.sha)) {
                    $candidateShas.Add($c.sha)
                }
            }
        } catch {
            # Ignore and try next path
        }
    }

    foreach ($sha in $candidateShas) {
        $zipUrl = "https://github.com/$owner/$repo/archive/$sha.zip"
        $tmpZip = Join-Path $ToolchainRoot 'github-assets-restore.zip'
        try {
            Write-Step "Telechargement unique des assets depuis le commit $($sha.Substring(0, 7))..."
            Download-FileFast -url $zipUrl -outFile $tmpZip
            if (Extract-AssetsFromZip -zipPath $tmpZip -dstDir $dstDir) {
                Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue
                return $true
            }
        } catch {
            # Try next commit
        } finally {
            Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue
        }
    }
    return $false
}

function Try-RecoverAssetsAutomatically([string]$targetAssetsDir) {
    $normExclude = $targetAssetsDir.TrimEnd('\').ToLowerInvariant()

    # 1. Check legacy public\assets inside this same repo
    $legacyPublic = Join-Path $RepoRoot 'public\assets'
    if (Test-AssetsReady $legacyPublic) {
        Write-Step "Synchronisation des assets depuis public\assets..."
        Sync-AssetTree -src $legacyPublic -dst $targetAssetsDir
        return $true
    }

    # 2. Check persistent local assets cache in %LOCALAPPDATA%\FelingardToolchain\assets-cache
    if (Test-AssetsReady $AssetsCacheDir) {
        Write-Step "Restauration rapide des assets depuis le cache local..."
        Sync-AssetTree -src $AssetsCacheDir -dst $targetAssetsDir
        return $true
    }

    # 3. Search local folders AND .zip archives in parent folders, Downloads, Desktop, Documents
    $searchRoots = New-Object System.Collections.Generic.List[string]
    $parent1 = Split-Path -Parent $RepoRoot
    if ($parent1 -and (Test-Path $parent1)) { $searchRoots.Add($parent1) }
    $parent2 = if ($parent1) { Split-Path -Parent $parent1 } else { $null }
    if ($parent2 -and (Test-Path $parent2) -and -not $searchRoots.Contains($parent2)) { $searchRoots.Add($parent2) }
    foreach ($special in @('Downloads', 'Desktop', 'Documents')) {
        $sp = Join-Path $env:USERPROFILE $special
        if ($sp -and (Test-Path $sp) -and -not $searchRoots.Contains($sp)) { $searchRoots.Add($sp) }
    }

    $checkedRoots = New-Object System.Collections.Generic.HashSet[string]
    foreach ($baseDir in $searchRoots) {
        # 3a. Extracted directories
        $dirs = Get-ChildItem -Path $baseDir -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'cat-quest|felingard' } |
            Sort-Object LastWriteTimeUtc -Descending

        foreach ($d in $dirs) {
            $candidates = New-Object System.Collections.Generic.List[string]
            $candidates.Add($d.FullName)
            $subDirs = Get-ChildItem -Path $d.FullName -Directory -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -match 'cat-quest|felingard' }
            foreach ($sd in $subDirs) { $candidates.Add($sd.FullName) }

            foreach ($candRoot in $candidates) {
                if (-not $checkedRoots.Add($candRoot.ToLowerInvariant())) { continue }
                foreach ($rel in @('native\Felingard.Godot\assets', 'public\assets', 'assets')) {
                    $probe = Join-Path $candRoot $rel
                    if ($probe.TrimEnd('\').ToLowerInvariant() -eq $normExclude) { continue }
                    if (Test-AssetsReady $probe) {
                        Write-Step "Recuperation automatique des assets depuis : $probe"
                        Sync-AssetTree -src $probe -dst $targetAssetsDir
                        return $true
                    }
                }
            }
        }

        # 3b. ZIP archives in Downloads / Desktop / parent folders
        $zips = Get-ChildItem -Path $baseDir -File -Filter '*.zip' -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'cat-quest|felingard' } |
            Sort-Object LastWriteTimeUtc -Descending
        foreach ($zf in $zips) {
            if (Extract-AssetsFromZip -zipPath $zf.FullName -dstDir $targetAssetsDir) {
                Write-Step "Recuperation automatique des assets depuis l'archive : $($zf.Name)"
                return $true
            }
        }
    }

    # 4. Try local .git history if cloned via git
    if (Try-RestoreAssetsFromGitHistory -dstDir $targetAssetsDir) {
        Write-Step "Assets restaures automatiquement depuis l'historique Git local."
        return $true
    }

    # 4b. Zero-prompt automatic download from known public assets snapshot
    $defaultAssetZip = 'https://github.com/adultehugo-dotcom/cat-quest-3-debugRepo/archive/cd07964.zip'
    $tmpDefaultZip = Join-Path $ToolchainRoot 'github-assets-default.zip'
    try {
        Write-Step "Telechargement automatique unique des assets 3D/audio (114 Mo)..."
        Download-FileFast -url $defaultAssetZip -outFile $tmpDefaultZip
        if (Extract-AssetsFromZip -zipPath $tmpDefaultZip -dstDir $targetAssetsDir) {
            Remove-Item $tmpDefaultZip -Force -ErrorAction SilentlyContinue
            return $true
        }
    } catch {
        # Fallback to interactive recovery below
    } finally {
        Remove-Item $tmpDefaultZip -Force -ErrorAction SilentlyContinue
    }

    # 5. Interactive one-time recovery from GitHub URL or local ZIP/folder path
    if (-not $SkipLaunch) {
        Write-Host ""
        Write-Host "==================================================================" -ForegroundColor Yellow
        Write-Host "  RECUPERATION UNIQUE DES ASSETS 3D / AUDIO (114 Mo)" -ForegroundColor Yellow
        Write-Host "==================================================================" -ForegroundColor Yellow
        Write-Host "Les fichiers binaires (modeles 3D, textures, sons) ne sont pas" -ForegroundColor White
        Write-Host "presents dans cette archive." -ForegroundColor White
        Write-Host ""
        Write-Host "Collez simplement l'URL de votre depot GitHub" -ForegroundColor Cyan
        Write-Host "  (ex: https://github.com/VOTRE_COMPTE/cat-quest-3-debugRepo)" -ForegroundColor Gray
        Write-Host "OU le chemin d'une ancienne archive .zip / dossier du jeu :" -ForegroundColor Cyan
        Write-Host ""
        $userInput = Read-Host "URL GitHub ou chemin local (Entree pour annuler)"
        if ($userInput) {
            $cleaned = $userInput.Trim().Trim('"')
            if ($cleaned -match '^https?://') {
                if (Try-RestoreAssetsFromGitHubUrl -repoUrl $cleaned -dstDir $targetAssetsDir) {
                    return $true
                }
            } elseif (Test-Path $cleaned) {
                $it = Get-Item $cleaned
                if ($it.PSIsContainer) {
                    foreach ($sub in @('', 'native\Felingard.Godot\assets', 'public\assets', 'assets')) {
                        $p = if ($sub) { Join-Path $cleaned $sub } else { $cleaned }
                        if (Test-AssetsReady $p) {
                            Sync-AssetTree -src $p -dst $targetAssetsDir
                            return $true
                        }
                    }
                } elseif ($it.Extension -eq '.zip') {
                    if (Extract-AssetsFromZip -zipPath $cleaned -dstDir $targetAssetsDir) {
                        return $true
                    }
                }
            }
        }
    }

    return $false
}

function Try-DownloadPolyHavenTexture([string]$slotName, [string[]]$candidateIds, [string]$outDir) {
    $diffTarget = Join-Path $outDir "${slotName}_albedo.jpg"
    $normTarget = Join-Path $outDir "${slotName}_normal.jpg"
    $roughTarget = Join-Path $outDir "${slotName}_roughness.jpg"
    if ((Test-Path $diffTarget) -and (Test-Path $normTarget)) { return $true }

    $headers = @{ 'User-Agent' = 'FelingardRealisticPBR/1.0' }
    foreach ($assetId in $candidateIds) {
        try {
            $files = Invoke-RestMethod -Uri "https://api.polyhaven.com/files/$assetId" -Headers $headers -TimeoutSec 15 -UseBasicParsing
            $diffUrl = $null
            if ($files.Diffuse -and $files.Diffuse.'1k') {
                if ($files.Diffuse.'1k'.jpg -and $files.Diffuse.'1k'.jpg.url) { $diffUrl = $files.Diffuse.'1k'.jpg.url }
                elseif ($files.Diffuse.'1k'.png -and $files.Diffuse.'1k'.png.url) { $diffUrl = $files.Diffuse.'1k'.png.url }
            }
            $normUrl = $null
            if ($files.nor_gl -and $files.nor_gl.'1k') {
                if ($files.nor_gl.'1k'.jpg -and $files.nor_gl.'1k'.jpg.url) { $normUrl = $files.nor_gl.'1k'.jpg.url }
                elseif ($files.nor_gl.'1k'.png -and $files.nor_gl.'1k'.png.url) { $normUrl = $files.nor_gl.'1k'.png.url }
            }
            $roughUrl = $null
            if ($files.Rough -and $files.Rough.'1k') {
                if ($files.Rough.'1k'.jpg -and $files.Rough.'1k'.jpg.url) { $roughUrl = $files.Rough.'1k'.jpg.url }
                elseif ($files.Rough.'1k'.png -and $files.Rough.'1k'.png.url) { $roughUrl = $files.Rough.'1k'.png.url }
            }

            if ($diffUrl -and $normUrl) {
                Download-FileFast -url $diffUrl -outFile $diffTarget
                Download-FileFast -url $normUrl -outFile $normTarget
                if ($roughUrl) {
                    try { Download-FileFast -url $roughUrl -outFile $roughTarget } catch { }
                }
                return $true
            }
        } catch {
            # Try next Poly Haven candidate ID
        }
    }
    return $false
}

function Try-DownloadPolyHavenGltfModel([string]$assetId, [string]$outDir, [string]$targetGltfName) {
    $gltfOut = Join-Path $outDir $targetGltfName
    if (Test-Path $gltfOut) { return $true }

    $headers = @{ 'User-Agent' = 'FelingardRealisticPBR/1.0' }
    try {
        $files = Invoke-RestMethod -Uri "https://api.polyhaven.com/files/$assetId" -Headers $headers -TimeoutSec 20 -UseBasicParsing
        if (-not $files.gltf) { return $false }

        $resNode = $null
        foreach ($res in @('1k', '2k')) {
            if ($files.gltf.$res -and $files.gltf.$res.gltf -and $files.gltf.$res.gltf.url) {
                $resNode = $files.gltf.$res.gltf
                break
            }
        }
        if (-not $resNode) { return $false }

        New-Item -ItemType Directory -Force -Path $outDir | Out-Null
        Download-FileFast -url $resNode.url -outFile $gltfOut

        if ($resNode.include) {
            foreach ($prop in $resNode.include.PSObject.Properties) {
                $relPath = $prop.Name.Replace('/', '\')
                $incUrl = $prop.Value.url
                if (-not $incUrl) { continue }
                $destFile = Join-Path $outDir $relPath
                if (-not (Test-Path $destFile)) {
                    Download-FileFast -url $incUrl -outFile $destFile
                }
            }
        }
        return (Test-Path $gltfOut)
    } catch {
        Remove-Item $gltfOut -Force -ErrorAction SilentlyContinue
        return $false
    }
}

function Sync-RealisticWebAssets([string]$targetAssetsDir) {
    $pbrCacheDir = Join-Path $RealisticWebCacheDir 'pbr'
    $shipCacheDir = Join-Path $RealisticWebCacheDir 'ship'
    $creatureCacheDir = Join-Path $RealisticWebCacheDir 'creatures'
    $stampFile = Join-Path $RealisticWebCacheDir '.pbr-v1.ready'

    New-Item -ItemType Directory -Force -Path $pbrCacheDir | Out-Null
    New-Item -ItemType Directory -Force -Path $shipCacheDir | Out-Null
    New-Item -ItemType Directory -Force -Path $creatureCacheDir | Out-Null

    if (-not (Test-Path $stampFile)) {
        Write-Step "Telechargement unique des assets PBR realistes CC0 (Poly Haven) + grand galion 3D..."
        $texSpecs = @(
            @{ Slot = 'grass';         Ids = @('leafy_grass', 'aerial_grass_rock', 'coast_sand_rocks_02') },
            @{ Slot = 'forest';        Ids = @('forest_leaves_02', 'forrest_ground_01', 'forest_leaves_03') },
            @{ Slot = 'snow';          Ids = @('snow_02', 'snow_01', 'snow_03') },
            @{ Slot = 'path';          Ids = @('cobblestone_floor_04', 'cobblestone_floor_02', 'cobblestone_floor_08') },
            @{ Slot = 'sand';          Ids = @('sand_01', 'coast_sand_01', 'aerial_beach_01') },
            @{ Slot = 'dungeon_wall';  Ids = @('castle_brick_02_red', 'medieval_blocks_03', 'stone_wall') },
            @{ Slot = 'dungeon_floor'; Ids = @('cobblestone_floor_08', 'stone_tile_01', 'mossy_cobblestone') }
        )

        $texOk = 0
        foreach ($spec in $texSpecs) {
            if (Try-DownloadPolyHavenTexture -slotName $spec.Slot -candidateIds $spec.Ids -outDir $pbrCacheDir) {
                $texOk++
            }
        }

        $shipOk = Try-DownloadPolyHavenGltfModel -assetId 'ship_pinnace' -outDir $shipCacheDir -targetGltfName 'galleon_pinnace.gltf'

        # Attempt CC0 realistic Loch Ness / Plesiosaur GLB fetch (built-in sculpted PBR Loch Ness takes over seamlessly if unreachable)
        $nessieOut = Join-Path $creatureCacheDir 'loch_ness.glb'
        if (-not (Test-Path $nessieOut)) {
            try {
                $grabPage = Invoke-WebRequest -Uri 'https://grab3d.com/model/plesiosaurier' -Headers @{ 'User-Agent' = 'FelingardRealisticPBR/1.0' } -TimeoutSec 10 -UseBasicParsing
                if ($grabPage.Content -match 'https?://[^"''\s]+\.glb') {
                    Download-FileFast -url $Matches[0] -outFile $nessieOut
                }
            } catch {
                # Built-in sculpted PBR Loch Ness Plesiosaur takes over seamlessly
            }
        }

        if ($texOk -gt 0 -or $shipOk) {
            Set-Content -Path $stampFile -Value "ok:$texOk|ship:$shipOk" -NoNewline
            Write-Step "Assets realistes web prets ($texOk packs PBR + galion 3D=$shipOk)."
        } else {
            Write-Step "Mode hors-ligne detecte : utilisation des textures PBR locales optimisees."
        }
    }

    $dstWebDir = Join-Path $targetAssetsDir 'realistic_web'
    if (Test-Path $RealisticWebCacheDir) {
        Sync-AssetTree -src $RealisticWebCacheDir -dst $dstWebDir
    }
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
        if ([string]::IsNullOrEmpty($_) -or $_ -match '[\s"()&^;'']') {
            $esc = $_ -replace '(\\*)"', '$1$1\"'
            $esc = $esc -replace '(\\+)$', '$1$1'
            '"' + $esc + '"'
        } else {
            $_
        }
    }) -join ' '

    Add-Content -LiteralPath $LogFile -Value ("`n=== $Label ===`n> `"$FilePath`" $quotedArgs`n") -Encoding UTF8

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

    if ($stdoutText) { Add-Content -LiteralPath $LogFile -Value $stdoutText -Encoding UTF8 }
    if ($stderrText) { Add-Content -LiteralPath $LogFile -Value $stderrText -Encoding UTF8 }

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
        if (-not (Test-Path -LiteralPath $p)) { continue }
        $item = Get-Item -LiteralPath $p
        if ($item.PSIsContainer) {
            Get-ChildItem -LiteralPath $p -Recurse -File |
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

    $assetsDirLocal = Join-Path $GodotProjectDir 'assets'
    if (Test-AssetsReady $assetsDirLocal) {
        $assetFiles = Get-ChildItem -LiteralPath $assetsDirLocal -Recurse -File |
            Where-Object { $_.Extension -notin @('.import', '.md', '.txt') -and $_.Name -ne '.gitkeep' }
        if ($assetFiles) {
            $totalBytes = ($assetFiles | Measure-Object -Property Length -Sum).Sum
            [void]$sb.AppendLine("assets|$($assetFiles.Count)|$totalBytes")
        }
    } else {
        [void]$sb.AppendLine("assets|MISSING")
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($sb.ToString())
    return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '')
}

function Test-ExportComplete {
    if (-not (Test-Path -LiteralPath $ExePath)) { return $false }
    if (-not (Test-Path -LiteralPath $PckPath)) { return $false }
    if ((Get-Item -LiteralPath $ExePath).Length -lt 1MB) { return $false }
    if ((Get-Item -LiteralPath $PckPath).Length -lt 1MB) { return $false }
    $godotDll = Get-ChildItem -LiteralPath $BuildDir -Recurse -Filter 'Felingard.Godot.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
    $coreDll = Get-ChildItem -LiteralPath $BuildDir -Recurse -Filter 'Felingard.Core.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
    return ($null -ne $godotDll -and $null -ne $coreDll)
}

trap {
    $errMsg = $_.Exception.Message
    $stackMsg = $_.ScriptStackTrace
    if ($BuildDir -and (Test-Path -LiteralPath $BuildDir)) {
        Add-Content -LiteralPath $LogFile -Value ("`n[FATAL ERROR] $errMsg`n$stackMsg`n") -Encoding UTF8 -ErrorAction SilentlyContinue
    }
    Write-Host ""
    Write-Host "[ERREUR FATALE] $errMsg" -ForegroundColor Red
    if ($LogFile) {
        Write-Host "Consultez le journal : $LogFile" -ForegroundColor Yellow
    }
    exit 1
}

$currentHash = Get-SourceFingerprint
$rawHash = if (Test-Path -LiteralPath $HashFile) { Get-Content -LiteralPath $HashFile -Raw -ErrorAction SilentlyContinue } else { '' }
$previousHash = if ($rawHash) { $rawHash.Trim() } else { '' }
$assetsDir = Join-Path $GodotProjectDir 'assets'

if (-not $ForceRebuild -and (Test-ExportComplete) -and (Test-AssetsReady $assetsDir) -and ($currentHash -eq $previousHash)) {
    if (-not $SkipLaunch) {
        $launchArgs = New-Object System.Collections.Generic.List[string]
        if ($Renderer -ne 'auto') {
            $launchArgs.Add('--rendering-method')
            $launchArgs.Add($Renderer)
        }
        if ($BenchmarkRenderer) { $launchArgs.Add('--benchmark-renderer') }
        if ($TestClothRig) { $launchArgs.Add('--test-cloth-rig') }
        Write-Step "Aucune modification detectee - lancement immediat du jeu (Renderer=$Renderer)..."
        if ($launchArgs.Count -gt 0) {
            Start-Process -FilePath $ExePath -ArgumentList ($launchArgs -join ' ') -WorkingDirectory $BuildDir
        } else {
            Start-Process -FilePath $ExePath -WorkingDirectory $BuildDir
        }
    }
    exit 0
}

Write-Step "Mise a jour detectee - preparation de l'application native Windows..."
New-Item -ItemType Directory -Force -Path $ToolchainRoot | Out-Null
New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null
Set-Content -LiteralPath $LogFile -Value "Felingard Native Build Log - $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')`nRepoRoot: $RepoRoot" -Encoding UTF8

# Stop any running instance so Windows releases file handles cleanly before export
$running = Get-Process -Name 'LesChroniquesDeFelingard' -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 300
}

# 1. Ensure 64-bit .NET 8 SDK (system x64 or portable x64)
$dotnetExe = $null
$sysDotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($sysDotnet -and ($sysDotnet.Source -notmatch 'Program Files \(x86\)')) {
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $sdks = & $sysDotnet.Source --list-sdks 2>$null
    $infoOut = (& $sysDotnet.Source --info 2>$null) -join "`n"
    $ErrorActionPreference = $prevEap
    if (($sdks -match '^8\.') -and ($infoOut -match 'Architecture:\s*x64|RID:.*x64')) {
        $dotnetExe = $sysDotnet.Source
    }
}
if (-not $dotnetExe) {
    $portableDotnet = Join-Path $DotnetDir 'dotnet.exe'
    $portableValid = $false
    if (Test-Path -LiteralPath $portableDotnet) {
        $prevEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        $pSdks = & $portableDotnet --list-sdks 2>$null
        $ErrorActionPreference = $prevEap
        if ($pSdks -match '^8\.') { $portableValid = $true }
    }
    if (-not $portableValid) {
        Write-Step "Telechargement unique du SDK .NET 8 portable (aucune installation requise)..."
        $installScript = Join-Path $ToolchainRoot 'dotnet-install.ps1'
        Download-FileFast -url 'https://dot.net/v1/dotnet-install.ps1' -outFile $installScript
        $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        if (-not (Test-Path -LiteralPath $psExe)) { $psExe = 'powershell.exe' }
        Invoke-NativeStep -Label 'Install .NET 8 portable' -FilePath $psExe -Arguments @(
            '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $installScript,
            '-Channel', '8.0', '-Architecture', 'x64', '-InstallDir', $DotnetDir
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
if (Test-Path -LiteralPath $GodotDir) {
    $candConsole = Get-ChildItem -LiteralPath $GodotDir -Recurse -Filter '*console.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    $candSharp = Get-ChildItem -LiteralPath $GodotDir -Recurse -Directory -Filter 'GodotSharp' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($candConsole -and $candSharp) {
        $godotConsole = $candConsole
    }
}
if (-not $godotConsole) {
    Write-Step "Telechargement unique du moteur portable Godot $GodotVersion (.NET)..."
    $godotZip = Join-Path $ToolchainRoot "Godot_v${GodotVersion}_mono_win64.zip"
    $godotUrl = "https://github.com/godotengine/godot/releases/download/${GodotVersion}/Godot_v${GodotVersion}_mono_win64.zip"
    Download-FileFast -url $godotUrl -outFile $godotZip
    Write-Step "Extraction du moteur portable Godot..."
    Expand-ZipFast -zipPath $godotZip -destDir $GodotDir
    Remove-Item -LiteralPath $godotZip -Force -ErrorAction SilentlyContinue
    $godotConsole = Get-ChildItem -LiteralPath $GodotDir -Recurse -Filter '*console.exe' | Select-Object -First 1
}
if (-not $godotConsole) {
    throw "Impossible de localiser l'executable Godot dans $GodotDir"
}
Write-Step "Moteur portable pret : $($godotConsole.Name)"

# 3. Ensure Godot 4.4.1-stable Mono export templates
$windowsReleaseTpl = Join-Path $TemplatesTargetDir 'windows_release_x86_64.exe'
$windowsDebugTpl = Join-Path $TemplatesTargetDir 'windows_debug_x86_64.exe'
$templatesReady = (Test-Path -LiteralPath $windowsReleaseTpl) -and (Test-Path -LiteralPath $windowsDebugTpl) -and
    ((Get-Item -LiteralPath $windowsReleaseTpl).Length -gt 10MB) -and ((Get-Item -LiteralPath $windowsDebugTpl).Length -gt 10MB)
if (-not $templatesReady) {
    Write-Step "Telechargement unique des modeles d'export Windows (Godot $GodotVersion, ~900 Mo)..."
    $tplZip = Join-Path $ToolchainRoot "godot_templates_${GodotVersion}.zip"
    $tplExtract = Join-Path $ToolchainRoot "godot_templates_extract"
    $tplUrl = "https://github.com/godotengine/godot/releases/download/${GodotVersion}/Godot_v${GodotVersion}_mono_export_templates.tpz"
    Download-FileFast -url $tplUrl -outFile $tplZip
    Write-Step "Extraction des modeles d'export Windows..."
    Expand-ZipFast -zipPath $tplZip -destDir $tplExtract
    New-Item -ItemType Directory -Force -Path $TemplatesTargetDir | Out-Null
    $inner = Join-Path $tplExtract 'templates'
    if (Test-Path -LiteralPath $inner) {
        Copy-Item -Path (Join-Path $inner '*') -Destination $TemplatesTargetDir -Recurse -Force
    } else {
        Copy-Item -Path (Join-Path $tplExtract '*') -Destination $TemplatesTargetDir -Recurse -Force
    }
    Remove-Item -LiteralPath $tplZip -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $tplExtract -Recurse -Force -ErrorAction SilentlyContinue
}

# 4. Ensure native game assets are present (automatic ZIP/folder/Git/GitHub recovery + persistent cache)
if (-not (Test-AssetsReady $assetsDir)) {
    [void](Try-RecoverAssetsAutomatically -targetAssetsDir $assetsDir)
}
if (-not (Test-AssetsReady $assetsDir)) {
    Write-Host ""
    Write-Host "[ERREUR] Impossible de recuperer les assets 3D/audio automatiquement." -ForegroundColor Red
    Write-Host "Placez votre dossier 'assets' dans : $assetsDir" -ForegroundColor Yellow
    throw "Dossier d'assets natif incomplet : $assetsDir"
}

# Keep persistent local backup cache up to date so future downloads always find assets instantly
if (-not (Test-AssetsReady $AssetsCacheDir)) {
    Write-Step "Mise en cache locale des assets dans $AssetsCacheDir..."
    Sync-AssetTree -src $assetsDir -dst $AssetsCacheDir
}

# 4b. Sync CC0 realistic PBR textures, 3D galleon & sea creature assets from Poly Haven / web
Sync-RealisticWebAssets -targetAssetsDir $assetsDir

# Recompute fingerprint now that all assets (including web PBR) are guaranteed present
$currentHash = Get-SourceFingerprint

# 5. Restore & compile C# solution in Godot's ExportRelease configuration
Write-Step "Compilation du moteur C# (Felingard.Core + Felingard.Godot)..."
Invoke-NativeStep -Label 'Restauration NuGet (.NET)' -FilePath $dotnetExe -Arguments @(
    'restore', $GodotSlnPath, '--nologo'
) -WorkingDirectory $GodotProjectDir

Invoke-NativeStep -Label 'Compilation C# Felingard.Core (ExportRelease)' -FilePath $dotnetExe -Arguments @(
    'build', $CoreProjectPath, '-c', 'ExportRelease', '--no-restore', '--nologo'
) -WorkingDirectory $GodotProjectDir

Invoke-NativeStep -Label 'Compilation C# Solution Felingard.Godot (ExportRelease)' -FilePath $dotnetExe -Arguments @(
    'build', $GodotSlnPath, '-c', 'ExportRelease', '--no-restore', '--nologo'
) -WorkingDirectory $GodotProjectDir

$compiledCoreDll = Join-Path $NativeDir 'Felingard.Core\bin\ExportRelease\net8.0\Felingard.Core.dll'
$compiledGodotDll = Join-Path $GodotProjectDir '.godot\mono\temp\bin\ExportRelease\Felingard.Godot.dll'
if (-not (Test-Path -LiteralPath $compiledCoreDll) -or -not (Test-Path -LiteralPath $compiledGodotDll)) {
    throw "Les assemblages C# compiles sont introuvables apres la compilation ExportRelease ($compiledCoreDll / $compiledGodotDll)."
}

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

Set-Content -LiteralPath $HashFile -Value $currentHash -NoNewline
Write-Step "Application prete : $ExePath"

if (-not $SkipLaunch) {
    $launchArgs = New-Object System.Collections.Generic.List[string]
    if ($Renderer -ne 'auto') {
        $launchArgs.Add('--rendering-method')
        $launchArgs.Add($Renderer)
    }
    if ($BenchmarkRenderer) { $launchArgs.Add('--benchmark-renderer') }
    if ($TestClothRig) { $launchArgs.Add('--test-cloth-rig') }
    Write-Step "Lancement de Les Chroniques de Felingard (Renderer=$Renderer)..."
    if ($launchArgs.Count -gt 0) {
        Start-Process -FilePath $ExePath -ArgumentList ($launchArgs -join ' ') -WorkingDirectory $BuildDir
    } else {
        Start-Process -FilePath $ExePath -WorkingDirectory $BuildDir
    }
}
