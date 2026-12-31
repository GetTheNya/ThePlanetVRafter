param(
    [string]$DistDir = "dist",
    [string]$ReadmePath = "README.md",
    [string]$OutputBlockPath = "",
    [string]$ReleaseTag = $env:GITHUB_REF_NAME,
    [string]$Repository = $env:GITHUB_REPOSITORY,
    [string]$ApiKey = $env:VT_API_KEY,
    [bool]$IncludeDebug = $true,
    [switch]$ApplyToReadme,
    [int]$MinRequestIntervalSeconds = 16,
    [int]$MaxPollAttempts = 30
)

$ErrorActionPreference = "Stop"

$script:LastRequestUtc = [DateTime]::MinValue

function Wait-VtSlot {
    if ($MinRequestIntervalSeconds -le 0) { return }
    $elapsed = ([DateTime]::UtcNow - $script:LastRequestUtc).TotalSeconds
    if ($elapsed -lt $MinRequestIntervalSeconds) {
        $wait = [Math]::Ceiling($MinRequestIntervalSeconds - $elapsed)
        Write-Host "Rate limit wait: ${wait}s..."
        Start-Sleep -Seconds $wait
    }
    $script:LastRequestUtc = [DateTime]::UtcNow
}

function Get-HttpStatusCode {
    param($ErrorRecord)
    try {
        if ($ErrorRecord.Exception -and $ErrorRecord.Exception.Response) {
            return [int]$ErrorRecord.Exception.Response.StatusCode
        }
    } catch {}
    return 0
}

function Invoke-VtRequest {
    param(
        [string]$Method = "GET",
        [string]$Uri,
        [hashtable]$Headers
    )

    $maxAttempts = 4
    for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
        Wait-VtSlot
        try {
            return Invoke-RestMethod -Method $Method -Uri $Uri -Headers $Headers
        } catch {
            $status = Get-HttpStatusCode $_
            if ($status -eq 404) {
                return $null
            }
            if ($status -eq 429 -and $attempt -lt $maxAttempts) {
                Write-Host "::warning::VirusTotal rate limit (429) on $Uri; waiting 65s (attempt $attempt/$maxAttempts)."
                Start-Sleep -Seconds 65
                $script:LastRequestUtc = [DateTime]::UtcNow
                continue
            }
            if ($status -ge 500 -and $status -lt 600 -and $attempt -lt $maxAttempts) {
                Write-Host "::warning::VirusTotal server error ($status) on $Uri; retrying in 20s (attempt $attempt/$maxAttempts)."
                Start-Sleep -Seconds 20
                $script:LastRequestUtc = [DateTime]::UtcNow
                continue
            }
            throw
        }
    }
}

function Upload-VtFile {
    param(
        [string]$FilePath,
        [string]$UploadUrl,
        [string]$ApiKeyValue
    )

    $fileName = Split-Path -Leaf $FilePath
    $maxAttempts = 3

    for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
        Wait-VtSlot
        $tmpResp = [System.IO.Path]::GetTempFileName()
        try {
            $httpCode = & curl.exe -sS -o $tmpResp -w "%{http_code}" -X POST $UploadUrl `
                -H "x-apikey: $ApiKeyValue" `
                -F "file=@$FilePath"
            $curlExit = $LASTEXITCODE
            $body = if (Test-Path $tmpResp) { Get-Content -Path $tmpResp -Raw } else { "" }

            if ($curlExit -ne 0) {
                throw "curl.exe failed (exit $curlExit) while uploading $fileName."
            }

            $code = 0
            [void][int]::TryParse(($httpCode | Out-String).Trim(), [ref]$code)

            if ($code -ge 200 -and $code -lt 300) {
                $parsed = $body | ConvertFrom-Json
                if (-not $parsed.data.id) {
                    throw "VirusTotal upload response missing analysis ID for ${fileName}: $body"
                }
                return [string]$parsed.data.id
            }

            if ($code -eq 429 -and $attempt -lt $maxAttempts) {
                Write-Host "::warning::VirusTotal upload rate limit (429) for $fileName; waiting 65s."
                Start-Sleep -Seconds 65
                $script:LastRequestUtc = [DateTime]::UtcNow
                continue
            }
            if ($code -ge 500 -and $code -lt 600 -and $attempt -lt $maxAttempts) {
                Write-Host "::warning::VirusTotal upload error ($code) for $fileName; retrying in 20s."
                Start-Sleep -Seconds 20
                $script:LastRequestUtc = [DateTime]::UtcNow
                continue
            }

            throw "VirusTotal upload failed for $fileName (HTTP $code): $body"
        } finally {
            if (Test-Path $tmpResp) {
                Remove-Item -Path $tmpResp -Force -ErrorAction SilentlyContinue
            }
        }
    }
}

function Get-VtStats {
    param($FileResponse)

    if (-not $FileResponse -or -not $FileResponse.data -or -not $FileResponse.data.attributes) {
        return $null
    }

    $attrs = $FileResponse.data.attributes
    $stats = $attrs.last_analysis_stats
    if (-not $stats) { return $null }

    $malicious = [int]$stats.malicious
    $suspicious = [int]$stats.suspicious
    $undetected = [int]$stats.undetected
    $harmless = [int]$stats.harmless
    $total = $malicious + $suspicious + $undetected + $harmless
    if ($total -le 0) { return $null }

    return [PSCustomObject]@{
        Flagged = ($malicious + $suspicious)
        Total   = $total
    }
}

function Get-VtReport {
    param(
        [string]$Label,
        [string]$FilePath,
        [hashtable]$Headers,
        [string]$ApiKeyValue
    )

    $fileName = Split-Path -Leaf $FilePath
    $sha256 = (Get-FileHash -Path $FilePath -Algorithm SHA256).Hash.ToLower()
    $guiUrl = "https://www.virustotal.com/gui/file/$sha256"

    Write-Host "Checking VirusTotal for $fileName ($sha256)..."
    $fileInfo = Invoke-VtRequest -Method "GET" -Uri "https://www.virustotal.com/api/v3/files/$sha256" -Headers $Headers
    $parsedStats = Get-VtStats -FileResponse $fileInfo

    if ($parsedStats) {
        Write-Host "Found existing report for ${fileName}: $($parsedStats.Flagged)/$($parsedStats.Total) detections."
    } else {
        $sizeBytes = (Get-Item -Path $FilePath).Length
        if ($sizeBytes -gt 32MB) {
            Write-Host "$fileName is larger than 32 MB ($([Math]::Round($sizeBytes / 1MB, 1)) MB); requesting large upload URL..."
            $uploadUrlResp = Invoke-VtRequest -Method "GET" -Uri "https://www.virustotal.com/api/v3/files/upload_url" -Headers $Headers
            $uploadUrl = [string]$uploadUrlResp.data
        } else {
            $uploadUrl = "https://www.virustotal.com/api/v3/files"
        }

        Write-Host "Uploading $fileName to VirusTotal..."
        $analysisId = Upload-VtFile -FilePath $FilePath -UploadUrl $uploadUrl -ApiKeyValue $ApiKeyValue
        Write-Host "Uploaded $fileName; analysis ID: $analysisId"

        $completed = $false
        for ($i = 1; $i -le $MaxPollAttempts; $i++) {
            $analysis = Invoke-VtRequest -Method "GET" -Uri "https://www.virustotal.com/api/v3/analyses/$analysisId" -Headers $Headers
            $status = if ($analysis -and $analysis.data -and $analysis.data.attributes) {
                [string]$analysis.data.attributes.status
            } else {
                "unknown"
            }
            Write-Host "  Poll $i/$MaxPollAttempts for ${fileName}: $status"
            if ($status -eq "completed") {
                $completed = $true
                break
            }
        }

        if ($completed) {
            $fileInfo = Invoke-VtRequest -Method "GET" -Uri "https://www.virustotal.com/api/v3/files/$sha256" -Headers $Headers
            $parsedStats = Get-VtStats -FileResponse $fileInfo
        } else {
            Write-Host "::warning::VirusTotal scan for $fileName did not finish in time. Linking pending report."
        }
    }

    return [PSCustomObject]@{
        Label   = $Label
        Name    = $fileName
        Sha256  = $sha256
        Url     = $guiUrl
        Pending = ($null -eq $parsedStats)
        Flagged = if ($parsedStats) { $parsedStats.Flagged } else { 0 }
        Total   = if ($parsedStats) { $parsedStats.Total } else { 0 }
    }
}

function Build-ReadmeBlock {
    param(
        [array]$Reports,
        [string]$Tag,
        [string]$Repo
    )

    $arrow = [char]0x2192

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("<!-- VT_REPORTS_START -->")
    $lines.Add("> [!NOTE]")
    $lines.Add("> The installer is not code-signed, so Windows SmartScreen may show **""Windows protected your PC""**. Click **More info** $arrow **Run anyway** to continue.")
    $lines.Add(">")
    $lines.Add("> **VirusTotal reports:**")

    foreach ($r in $Reports) {
        if ($r.Pending) {
            $lines.Add("> - **$($r.Label):** [Scan in progress]($($r.Url))")
        } else {
            $lines.Add("> - **$($r.Label):** [$($r.Flagged)/$($r.Total) detections]($($r.Url))")
        }
    }

    $lines.Add("<!-- VT_REPORTS_END -->")
    return ($lines -join "`n")
}

function Update-ReadmeFile {
    param(
        [string]$Path,
        [string]$Block
    )

    if (-not (Test-Path $Path)) {
        throw "README file not found at $Path"
    }

    $raw = [System.IO.File]::ReadAllText((Resolve-Path $Path), [System.Text.Encoding]::UTF8)
    $useCrlf = $raw.Contains("`r`n")
    $normalizedBlock = if ($useCrlf) {
        ($Block -replace "`r?`n", "`r`n")
    } else {
        ($Block -replace "`r`n", "`n")
    }

    $pattern = '(?s)<!-- VT_REPORTS_START -->.*?<!-- VT_REPORTS_END -->'
    if ($raw -notmatch $pattern) {
        throw "Could not find <!-- VT_REPORTS_START --> ... <!-- VT_REPORTS_END --> markers in $Path"
    }

    $evaluator = [System.Text.RegularExpressions.MatchEvaluator]{ param($m) $normalizedBlock }
    $updated = [regex]::Replace($raw, $pattern, $evaluator)

    if ($updated -ne $raw) {
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText((Resolve-Path $Path), $updated, $utf8NoBom)
        Write-Host "Updated $Path."
        return $true
    }

    Write-Host "$Path is already up to date."
    return $false
}

if ([string]::IsNullOrWhiteSpace($ApiKey)) {
    Write-Host "::warning::VT_API_KEY secret is not set. Skipping VirusTotal scan and README report update."
    exit 0
}

if (-not (Test-Path $DistDir)) {
    Write-Host "::warning::Distribution directory '$DistDir' not found. Skipping VirusTotal scan."
    exit 0
}

$targets = New-Object System.Collections.Generic.List[object]

Get-ChildItem -Path $DistDir -Filter "ThePlanetVRafter-Installer-*.exe" -File | Sort-Object Name | ForEach-Object {
    $targets.Add([PSCustomObject]@{ Label = "Installer"; File = $_ })
}
Get-ChildItem -Path $DistDir -Filter "ThePlanetVRafter-v*.zip" -File | Where-Object { $_.Name -notlike "*-Debug.zip" } | Sort-Object Name | ForEach-Object {
    $targets.Add([PSCustomObject]@{ Label = "Release ZIP"; File = $_ })
}
if ($IncludeDebug) {
    Get-ChildItem -Path $DistDir -Filter "ThePlanetVRafter-v*-Debug.zip" -File | Sort-Object Name | ForEach-Object {
        $targets.Add([PSCustomObject]@{ Label = "Debug ZIP"; File = $_ })
    }
}

if ($targets.Count -eq 0) {
    Write-Host "::warning::No release artifacts found in '$DistDir'. Skipping VirusTotal scan."
    exit 0
}

$headers = @{
    "x-apikey" = $ApiKey
    "Accept"   = "application/json"
}

$reports = @()
foreach ($t in $targets) {
    $reports += Get-VtReport -Label $t.Label -FilePath $t.File.FullName -Headers $headers -ApiKeyValue $ApiKey
}

$block = Build-ReadmeBlock -Reports $reports -Tag $ReleaseTag -Repo $Repository

if (-not [string]::IsNullOrWhiteSpace($OutputBlockPath)) {
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($OutputBlockPath, $block, $utf8NoBom)
    Write-Host "Wrote VirusTotal README block to $OutputBlockPath"
}

if ($ApplyToReadme) {
    [void](Update-ReadmeFile -Path $ReadmePath -Block $block)
}
