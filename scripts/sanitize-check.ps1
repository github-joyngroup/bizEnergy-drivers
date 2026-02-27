# sanitize-check.ps1 — Windows version of sanitization check
# Run as: powershell -ExecutionPolicy Bypass -File scripts/sanitize-check.ps1 [-Mode All]

param(
    [ValidateSet("Staged", "All")]
    [string]$Mode = "Staged"
)

$ErrorActionPreference = "Stop"
$Found = 0
$Warnings = 0

# Get files to check
if ($Mode -eq "All") {
    $Files = Get-ChildItem -Recurse -File -Include *.cs,*.csproj,*.json,*.yml,*.yaml,*.md,*.sh,*.ps1,*.txt,*.xml,*.props,*.env*,Dockerfile* |
        Where-Object { $_.FullName -notmatch '\\(\.git|bin|obj|node_modules)\\' -and $_.Name -notmatch 'sanitize-check' } |
        ForEach-Object { $_.FullName }
} else {
    $Files = git diff --cached --name-only --diff-filter=ACM 2>$null
    if (-not $Files) {
        Write-Host "No staged files to check." -ForegroundColor Green
        exit 0
    }
}

Write-Host "Sanitization check - scanning $($Files.Count) files..."
Write-Host ""

function Test-Pattern {
    param(
        [string]$Category,
        [string]$Pattern,
        [string]$Description,
        [string]$Severity = "ERROR"
    )

    foreach ($file in $Files) {
        if ($file -match 'sanitize-check') { continue }
        if (-not (Test-Path $file)) { continue }

        $matches = Select-String -Path $file -Pattern $Pattern -AllMatches 2>$null
        foreach ($match in $matches) {
            if ($Severity -eq "ERROR") {
                Write-Host "[BLOCKED] ${Category}: $Description" -ForegroundColor Red
                Write-Host "  File: $file"
                Write-Host "  $($match.Line.Trim())"
                Write-Host ""
                $script:Found++
            } else {
                Write-Host "[WARNING] ${Category}: $Description" -ForegroundColor Yellow
                Write-Host "  File: $file"
                Write-Host "  $($match.Line.Trim())"
                Write-Host ""
                $script:Warnings++
            }
        }
    }
}

# Category 1: API Keys & Tokens
Test-Pattern "API Keys" 'sk-[a-zA-Z0-9]{20,}' "OpenAI/Anthropic API key"
Test-Pattern "API Keys" 'api[_-]?key\s*[:=]\s*"[^"]{10,}"' "API key assignment"

# Category 2: Passwords & Secrets
Test-Pattern "Secrets" 'password\s*[:=]\s*"[^"]*[^{}]"' "Hardcoded password"
Test-Pattern "Secrets" 'secret\s*[:=]\s*"[^"]*[^{}]"' "Hardcoded secret"

# Category 3: Connection Strings
Test-Pattern "Connection" 'Host=.*Password=' "PostgreSQL connection string"

# Category 4: Hardware IDs
Test-Pattern "Hardware IDs" 'EC99F467|EC99FBB6|EC9A0DDB|126BF82F|126BC2A1' "EO charger address"

# Category 5: Internal URLs
Test-Pattern "Internal URLs" 'infosistema\.com' "Internal company URL"
Test-Pattern "Internal URLs" 'joyngroup' "Internal group reference"

# Category 7: EO Protocol
Test-Pattern "EO Protocol" '0x810F|0x8101' "EO register address"
Test-Pattern "EO Protocol" 'EoProtocol|EoPacket|EoStatusDecoder|EoHub|EoDriver' "EO class reference"

# Category 8: File Paths
Test-Pattern "File Paths" 'C:\\Users\\' "Windows user path"

# Category 10: Certificates
Test-Pattern "Certificates" 'BEGIN (RSA |EC )?PRIVATE KEY' "Private key content"

# Summary
Write-Host "━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━"
if ($Found -gt 0) {
    Write-Host "BLOCKED: $Found prohibited pattern(s) found." -ForegroundColor Red
    exit 1
} elseif ($Warnings -gt 0) {
    Write-Host "PASSED with $Warnings warning(s)." -ForegroundColor Yellow
    exit 0
} else {
    Write-Host "PASSED: No prohibited content found." -ForegroundColor Green
    exit 0
}
