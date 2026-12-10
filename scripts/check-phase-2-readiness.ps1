param(
    [string]$RepoRoot = "C:\source\private-document-rag-system",

    [switch]$RunBackendBuild,
    [switch]$RunBackendTests,
    [switch]$RunFrontendBuild,
    [switch]$RunFrontendLint,
    [switch]$CheckHttpEndpoints
)

$ErrorActionPreference = "Continue"

$script:Passed = 0
$script:Warned = 0
$script:Failed = 0

function Write-Section {
    param([string]$Title)
    Write-Host ""
    Write-Host "============================================================" -ForegroundColor DarkGray
    Write-Host $Title -ForegroundColor Cyan
    Write-Host "============================================================" -ForegroundColor DarkGray
}

function Pass {
    param([string]$Message)
    $script:Passed++
    Write-Host "[PASS] $Message" -ForegroundColor Green
}

function Warn {
    param([string]$Message)
    $script:Warned++
    Write-Host "[WARN] $Message" -ForegroundColor Yellow
}

function Fail {
    param([string]$Message)
    $script:Failed++
    Write-Host "[FAIL] $Message" -ForegroundColor Red
}

function Info {
    param([string]$Message)
    Write-Host "[INFO] $Message" -ForegroundColor Gray
}

function Test-PathPass {
    param(
        [string]$Path,
        [string]$Description
    )

    if (Test-Path $Path) {
        Pass "$Description exists: $Path"
        return $true
    }

    Fail "$Description missing: $Path"
    return $false
}

function Test-FileContains {
    param(
        [string]$Path,
        [string]$Pattern,
        [string]$Description,
        [switch]$Regex
    )

    if (-not (Test-Path $Path)) {
        Fail "$Description cannot be checked because file is missing: $Path"
        return
    }

    try {
        $content = Get-Content -LiteralPath $Path -Raw -ErrorAction Stop
    }
    catch {
        Fail "$Description could not read file: $($_.Exception.Message)"
        return
    }

    if ($Regex) {
        if ($content -match $Pattern) {
            Pass $Description
        }
        else {
            Fail "$Description. Pattern not found: $Pattern"
        }
    }
    else {
        if ($content.Contains($Pattern)) {
            Pass $Description
        }
        else {
            Fail "$Description. Text not found: $Pattern"
        }
    }
}

function Test-FileContainsWarn {
    param(
        [string]$Path,
        [string]$Pattern,
        [string]$Description,
        [switch]$Regex
    )

    if (-not (Test-Path $Path)) {
        Warn "$Description cannot be checked because file is missing: $Path"
        return
    }

    try {
        $content = Get-Content -LiteralPath $Path -Raw -ErrorAction Stop
    }
    catch {
        Warn "$Description could not read file: $($_.Exception.Message)"
        return
    }

    if ($Regex) {
        if ($content -match $Pattern) {
            Pass $Description
        }
        else {
            Warn "$Description. Pattern not found: $Pattern"
        }
    }
    else {
        if ($content.Contains($Pattern)) {
            Pass $Description
        }
        else {
            Warn "$Description. Text not found: $Pattern"
        }
    }
}

function Invoke-CommandCheck {
    param(
        [string]$Command,
        [string[]]$Arguments,
        [string]$Description,
        [string]$WorkingDirectory = $RepoRoot
    )

    Info "Running: $Command $($Arguments -join ' ')"

    $locationPushed = $false
    try {
        Push-Location -LiteralPath $WorkingDirectory -ErrorAction Stop
        $locationPushed = $true

        $global:LASTEXITCODE = 0
        & $Command @Arguments
        $exitCode = $LASTEXITCODE

        if ($exitCode -eq 0) {
            Pass $Description
        }
        else {
            Fail "$Description failed with exit code $exitCode"
        }
    }
    catch {
        Fail "$Description failed: $($_.Exception.Message)"
    }
    finally {
        if ($locationPushed) {
            Pop-Location
        }
    }
}

Write-Section "Phase 2 Readiness Check"

Info "Repo root: $RepoRoot"

if (-not (Test-Path $RepoRoot)) {
    Fail "Repository root does not exist: $RepoRoot"
    Write-Host ""
    Write-Host "Fix RepoRoot or run with:" -ForegroundColor Yellow
    Write-Host ".\scripts\check-phase-2-readiness.ps1 -RepoRoot `"C:\source\private-document-rag-system`"" -ForegroundColor Yellow
    exit 1
}

Push-Location $RepoRoot

try {
    Write-Section "Repository Structure"

    Test-PathPass "$RepoRoot\frontend" "Frontend folder" | Out-Null
    Test-PathPass "$RepoRoot\backend" "Backend folder" | Out-Null
    Test-PathPass "$RepoRoot\docs" "Docs folder" | Out-Null
    Test-PathPass "$RepoRoot\scripts" "Scripts folder" | Out-Null
    Test-PathPass "$RepoRoot\README.md" "README.md" | Out-Null
    Test-PathPass "$RepoRoot\.gitignore" ".gitignore" | Out-Null
    Test-PathPass "$RepoRoot\docker-compose.yml" "docker-compose.yml" | Out-Null

    Write-Section "Backend Structure"

    Test-PathPass "$RepoRoot\backend\PrivateRag.slnx" "Backend solution file .slnx" | Out-Null

    if (Test-Path "$RepoRoot\backend\PrivateRag.sln") {
        Warn "backend/PrivateRag.sln exists. Phase instructions say use backend/PrivateRag.slnx, not .sln."
    }
    else {
        Pass "backend/PrivateRag.sln is not present or not used"
    }

    Test-PathPass "$RepoRoot\backend\src\PrivateRag.Api" "PrivateRag.Api project folder" | Out-Null
    Test-PathPass "$RepoRoot\backend\src\PrivateRag.Application" "PrivateRag.Application project folder" | Out-Null
    Test-PathPass "$RepoRoot\backend\src\PrivateRag.Domain" "PrivateRag.Domain project folder" | Out-Null
    Test-PathPass "$RepoRoot\backend\src\PrivateRag.Infrastructure" "PrivateRag.Infrastructure project folder" | Out-Null
    Test-PathPass "$RepoRoot\backend\tests\PrivateRag.Api.Tests" "PrivateRag.Api.Tests folder" | Out-Null

    Write-Section "Frontend Structure"

    Test-PathPass "$RepoRoot\frontend\package.json" "frontend/package.json" | Out-Null
    Test-PathPass "$RepoRoot\frontend\app\page.tsx" "frontend/app/page.tsx" | Out-Null

    if (Test-Path "$RepoRoot\frontend\components\DocumentsSection.tsx") {
        Pass "DocumentsSection component exists"
    }
    else {
        Warn "DocumentsSection component does not exist yet. This is expected before applying Phase 2 code."
    }

    if (Test-Path "$RepoRoot\frontend\lib\documents.ts") {
        Pass "documents API helper exists"
    }
    else {
        Warn "documents API helper does not exist yet. This is expected before applying Phase 2 code."
    }

    Write-Section "Frontend Dashboard Preservation Indicators"

    $pagePath = "$RepoRoot\frontend\app\page.tsx"

    Test-FileContainsWarn $pagePath "Private Document RAG System" "Dashboard appears to include project name"
    Test-FileContainsWarn $pagePath "/health" "Dashboard appears to call backend health endpoint"
    Test-FileContainsWarn $pagePath "/api/system/database-status" "Dashboard appears to call database status endpoint"
    Test-FileContainsWarn $pagePath "RAG" "Dashboard appears to mention future RAG features"

    if (Test-Path "$RepoRoot\frontend\components\DocumentsSection.tsx") {
        Test-FileContainsWarn $pagePath "DocumentsSection" "Dashboard imports/renders DocumentsSection"
    }

    Write-Section "Frontend Package Scripts"

    $packageJsonPath = "$RepoRoot\frontend\package.json"

    if (Test-Path $packageJsonPath) {
        try {
            $packageJson = Get-Content $packageJsonPath -Raw | ConvertFrom-Json
            $scripts = $packageJson.scripts

            if ($scripts.dev) {
                Pass "Frontend has dev script: $($scripts.dev)"
            }
            else {
                Warn "Frontend package.json has no dev script"
            }

            if ($scripts.build) {
                Pass "Frontend has build script: $($scripts.build)"
            }
            else {
                Warn "Frontend package.json has no build script"
            }

            if ($scripts.lint) {
                Pass "Frontend has lint script: $($scripts.lint)"
            }
            else {
                Warn "Frontend package.json has no lint script. Do not add lint infrastructure just for Phase 2."
            }
        }
        catch {
            Fail "Could not parse frontend/package.json: $($_.Exception.Message)"
        }
    }

    Write-Section "Environment Variable / API Base URL Checks"

    if (Test-Path "$RepoRoot\frontend\lib\documents.ts") {
        Test-FileContainsWarn "$RepoRoot\frontend\lib\documents.ts" "NEXT_PUBLIC_API_BASE_URL" "documents.ts uses NEXT_PUBLIC_API_BASE_URL"
        Test-FileContainsWarn "$RepoRoot\frontend\lib\documents.ts" "http://localhost:5000" "documents.ts has localhost:5000 fallback"
        Test-FileContainsWarn "$RepoRoot\frontend\lib\documents.ts" "/api/documents/upload" "documents.ts includes upload endpoint"
        Test-FileContainsWarn "$RepoRoot\frontend\lib\documents.ts" "/api/documents" "documents.ts includes documents endpoint"
    }
    else {
        Warn "Skipping frontend API helper checks because frontend/lib/documents.ts does not exist yet"
    }

    if (Test-Path "$RepoRoot\frontend\.env.local") {
        Test-FileContainsWarn "$RepoRoot\frontend\.env.local" "NEXT_PUBLIC_API_BASE_URL=http://localhost:5000" "frontend/.env.local points to backend localhost:5000"
    }
    else {
        Warn "frontend/.env.local does not exist. This is okay if code has localhost:5000 fallback."
    }

    Write-Section "Docker Compose PostgreSQL Port Mapping"

    Test-FileContains "$RepoRoot\docker-compose.yml" "5433:5432" "docker-compose.yml maps host port 5433 to container port 5432"

    if (Test-Path "$RepoRoot\docker-compose.yml") {
        $compose = Get-Content "$RepoRoot\docker-compose.yml" -Raw

        if ($compose -match "5432:5432") {
            Fail "docker-compose.yml appears to map 5432:5432. Do not change local host port back to 5432."
        }
        else {
            Pass "docker-compose.yml does not appear to map 5432:5432"
        }
    }

    Write-Section "Storage and Git Ignore Checks"

    Test-FileContains "$RepoRoot\.gitignore" "storage/" ".gitignore includes storage/"

    if (Test-Path "$RepoRoot\storage\documents") {
        Pass "Root storage/documents folder exists"
    }
    else {
        Warn "Root storage/documents folder does not exist. It may be created when documents are uploaded."
    }

    if (Test-Path "$RepoRoot\backend\src\PrivateRag.Api\storage") {
        Fail "Old wrong storage folder exists: backend/src/PrivateRag.Api/storage"
    }
    else {
        Pass "Old wrong storage folder is not present"
    }

    Write-Section "Git Tracking Checks"

    $gitAvailable = $false

    try {
        git --version | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $gitAvailable = $true
            Pass "Git is available"
        }
        else {
            Warn "Git command returned a non-zero exit code"
        }
    }
    catch {
        Warn "Git is not available in PATH"
    }

    if ($gitAvailable) {
        $insideWorkTree = git rev-parse --is-inside-work-tree 2>$null

        if ($insideWorkTree -eq "true") {
            Pass "Current folder is inside a Git work tree"

            $trackedStorage = git ls-files storage backend/src/PrivateRag.Api/storage 2>$null

            if ([string]::IsNullOrWhiteSpace($trackedStorage)) {
                Pass "No tracked files found under storage/ or backend/src/PrivateRag.Api/storage/"
            }
            else {
                Fail "Git is tracking files under storage paths:`n$trackedStorage"
            }

            $status = git status --short

            if ($status) {
                Info "Current git status:"
                $status | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }

                $badStatus = $status | Where-Object {
                    $_ -match "storage/" -or
                    $_ -match "backend/src/PrivateRag.Api/storage/" -or
                    $_ -match "sample\.txt" -or
                    $_ -match "sample\.md" -or
                    $_ -match "sample\.pdf" -or
                    $_ -match "real-text\.pdf" -or
                    $_ -match "empty\.txt" -or
                    $_ -match "bad\.exe" -or
                    $_ -match "large\.txt"
                }

                if ($badStatus) {
                    Fail "Git status includes storage or local test files that should not be committed"
                }
                else {
                    Pass "Git status does not show known storage/test files"
                }
            }
            else {
                Pass "Git status is clean"
            }
        }
        else {
            Warn "Repo root is not inside a Git work tree according to git"
        }
    }

    Write-Section "Local Test File Cleanup Checks"

    $knownTestFiles = @(
        "sample.txt",
        "sample.md",
        "sample.pdf",
        "real-text.pdf",
        "empty.txt",
        "bad.exe",
        "large.txt"
    )

    foreach ($file in $knownTestFiles) {
        $path = Join-Path $RepoRoot $file

        if (Test-Path $path) {
            Fail "Local test file exists and should be removed before commit: $file"
        }
        else {
            Pass "Local test file not present: $file"
        }
    }

    Write-Section "Documentation Checks"

    Test-PathPass "$RepoRoot\docs\phase-0.md" "docs/phase-0.md" | Out-Null

    if (Test-Path "$RepoRoot\docs\phase-1.md") {
        Pass "docs/phase-1.md exists"
    }
    else {
        Warn "docs/phase-1.md does not exist yet. Add it for Phase 1 completion documentation."
    }

    Test-PathPass "$RepoRoot\docs\architecture.md" "docs/architecture.md" | Out-Null
    Test-PathPass "$RepoRoot\docs\setup.md" "docs/setup.md" | Out-Null

    $docsToCheck = @(
        "$RepoRoot\README.md",
        "$RepoRoot\docs\architecture.md",
        "$RepoRoot\docs\setup.md"
    )

    if (Test-Path "$RepoRoot\docs\phase-1.md") {
        $docsToCheck += "$RepoRoot\docs\phase-1.md"
    }

    foreach ($doc in $docsToCheck) {
        $docName = $doc.Replace("$RepoRoot\", "")

        Test-FileContainsWarn $doc ".txt" "$docName mentions .txt"
        Test-FileContainsWarn $doc ".md" "$docName mentions .md"
        Test-FileContainsWarn $doc ".pdf" "$docName mentions .pdf"
        Test-FileContainsWarn $doc "10 MB" "$docName mentions 10 MB upload limit"
        Test-FileContainsWarn $doc "storage/documents" "$docName mentions storage/documents"
        Test-FileContainsWarn $doc "PostgreSQL" "$docName mentions PostgreSQL"
        Test-FileContainsWarn $doc "PdfPig" "$docName mentions PdfPig"
        Test-FileContainsWarn $doc "UglyToad.PdfPig 1.7.0-custom-5" "$docName mentions exact PdfPig package note"
        Test-FileContainsWarn $doc "OCR" "$docName mentions OCR limitation/exclusion"
        Test-FileContainsWarn $doc "embeddings" "$docName mentions embeddings exclusion"
        Test-FileContainsWarn $doc "vector search" "$docName mentions vector search exclusion"
        Test-FileContainsWarn $doc "MCP" "$docName mentions MCP exclusion"
        Test-FileContainsWarn $doc "5433" "$docName mentions PostgreSQL host port 5433"
    }

    Write-Section "Backend API Code Indicator Checks"

    $backendFiles = Get-ChildItem "$RepoRoot\backend\src" -Recurse -File -Include *.cs -ErrorAction SilentlyContinue

    if ($backendFiles) {
        $backendCombined = ($backendFiles | ForEach-Object {
            Get-Content $_.FullName -Raw -ErrorAction SilentlyContinue
        }) -join "`n"

        if ($backendCombined -match "api/documents|DocumentsController|Documents") {
            Pass "Backend code appears to include document API indicators"
        }
        else {
            Warn "Backend document API indicators not found by simple text scan"
        }

        if ($backendCombined -match "PdfPig|UglyToad") {
            Pass "Backend code appears to include PdfPig/UglyToad indicators"
        }
        else {
            Warn "Backend PdfPig/UglyToad indicators not found by simple text scan"
        }

        if ($backendCombined -match "storage[/\\]documents|storage") {
            Pass "Backend code appears to include storage indicators"
        }
        else {
            Warn "Backend storage indicators not found by simple text scan"
        }
    }
    else {
        Warn "No backend C# files found to scan"
    }

    Write-Section "Tool Availability"

    try {
        $dotnetVersion = dotnet --version
        Pass ".NET SDK available: $dotnetVersion"
    }
    catch {
        Fail ".NET SDK not available in PATH"
    }

    try {
        $nodeVersion = node --version
        Pass "Node.js available: $nodeVersion"
    }
    catch {
        Fail "Node.js not available in PATH"
    }

    try {
        $npmVersion = npm --version
        Pass "npm available: $npmVersion"
    }
    catch {
        Fail "npm not available in PATH"
    }

    try {
        $dockerVersion = docker --version
        Pass "Docker available: $dockerVersion"
    }
    catch {
        Warn "Docker not available or not running"
    }

    try {
        $dockerComposeVersion = docker compose version
        Pass "Docker Compose available: $dockerComposeVersion"
    }
    catch {
        Warn "Docker Compose not available or Docker not running"
    }

    Write-Section "Docker Runtime Checks"

    try {
        $composePs = docker compose ps 2>$null

        if ($LASTEXITCODE -eq 0) {
            Pass "docker compose ps completed"
            $composePs | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }
        }
        else {
            Warn "docker compose ps did not complete successfully. PostgreSQL may not be running."
        }
    }
    catch {
        Warn "Could not run docker compose ps: $($_.Exception.Message)"
    }

    Write-Section "HTTP Endpoint Checks"

    if ($CheckHttpEndpoints) {
        try {
            $health = Invoke-WebRequest -Uri "http://localhost:5000/health" -UseBasicParsing -TimeoutSec 5
            if ($health.StatusCode -ge 200 -and $health.StatusCode -lt 300) {
                Pass "Backend health endpoint responded with HTTP $($health.StatusCode)"
            }
            else {
                Fail "Backend health endpoint responded with HTTP $($health.StatusCode)"
            }
        }
        catch {
            Fail "Backend health endpoint not reachable: $($_.Exception.Message)"
        }

        try {
            $db = Invoke-WebRequest -Uri "http://localhost:5000/api/system/database-status" -UseBasicParsing -TimeoutSec 5
            if ($db.StatusCode -ge 200 -and $db.StatusCode -lt 300) {
                Pass "Database status endpoint responded with HTTP $($db.StatusCode)"
            }
            else {
                Fail "Database status endpoint responded with HTTP $($db.StatusCode)"
            }
        }
        catch {
            Fail "Database status endpoint not reachable: $($_.Exception.Message)"
        }

        try {
            $documents = Invoke-WebRequest -Uri "http://localhost:5000/api/documents" -UseBasicParsing -TimeoutSec 5
            if ($documents.StatusCode -ge 200 -and $documents.StatusCode -lt 300) {
                Pass "Documents list endpoint responded with HTTP $($documents.StatusCode)"
            }
            else {
                Fail "Documents list endpoint responded with HTTP $($documents.StatusCode)"
            }
        }
        catch {
            Fail "Documents list endpoint not reachable: $($_.Exception.Message)"
        }

        try {
            $frontend = Invoke-WebRequest -Uri "http://localhost:3000" -UseBasicParsing -TimeoutSec 5
            if ($frontend.StatusCode -ge 200 -and $frontend.StatusCode -lt 300) {
                Pass "Frontend responded at http://localhost:3000 with HTTP $($frontend.StatusCode)"
            }
            else {
                Warn "Frontend responded with HTTP $($frontend.StatusCode)"
            }
        }
        catch {
            Warn "Frontend not reachable at http://localhost:3000. Start it with npm run dev if you want this check to pass."
        }
    }
    else {
        Info "Skipped HTTP endpoint checks. Re-run with -CheckHttpEndpoints after starting backend/frontend."
    }

    Write-Section "Backend Build/Test Checks"

    if ($RunBackendBuild) {
        Invoke-CommandCheck `
            -Command "dotnet" `
            -Arguments @("build", "backend/PrivateRag.slnx") `
            -Description "Backend build passes" `
            -WorkingDirectory $RepoRoot
    }
    else {
        Info "Skipped backend build. Re-run with -RunBackendBuild."
    }

    if ($RunBackendTests) {
        Invoke-CommandCheck `
            -Command "dotnet" `
            -Arguments @("test", "backend/PrivateRag.slnx") `
            -Description "Backend tests pass" `
            -WorkingDirectory $RepoRoot
    }
    else {
        Info "Skipped backend tests. Re-run with -RunBackendTests."
    }

    Write-Section "Frontend Build/Lint Checks"

    if ($RunFrontendBuild) {
        if (Test-Path "$RepoRoot\frontend\package.json") {
            Invoke-CommandCheck `
                -Command "npm" `
                -Arguments @("run", "build") `
                -Description "Frontend build passes" `
                -WorkingDirectory "$RepoRoot\frontend"
        }
        else {
            Fail "Cannot run frontend build because frontend/package.json is missing"
        }
    }
    else {
        Info "Skipped frontend build. Re-run with -RunFrontendBuild."
    }

    if ($RunFrontendLint) {
        if (Test-Path "$RepoRoot\frontend\package.json") {
            try {
                $packageJson = Get-Content "$RepoRoot\frontend\package.json" -Raw | ConvertFrom-Json

                if ($packageJson.scripts.lint) {
                    Invoke-CommandCheck `
                        -Command "npm" `
                        -Arguments @("run", "lint") `
                        -Description "Frontend lint passes" `
                        -WorkingDirectory "$RepoRoot\frontend"
                }
                else {
                    Warn "Skipping npm run lint because no lint script exists"
                }
            }
            catch {
                Fail "Could not parse frontend/package.json for lint check: $($_.Exception.Message)"
            }
        }
        else {
            Fail "Cannot run frontend lint because frontend/package.json is missing"
        }
    }
    else {
        Info "Skipped frontend lint. Re-run with -RunFrontendLint if package.json has a lint script."
    }

    Write-Section "Summary"

    Write-Host "Passed: $script:Passed" -ForegroundColor Green
    Write-Host "Warnings: $script:Warned" -ForegroundColor Yellow
    Write-Host "Failed: $script:Failed" -ForegroundColor Red

    Write-Host ""

    if ($script:Failed -eq 0) {
        Write-Host "Result: No hard failures found by this script." -ForegroundColor Green
    }
    else {
        Write-Host "Result: Hard failures found. Fix the failed items before committing Phase 2." -ForegroundColor Red
    }

    if ($script:Warned -gt 0) {
        Write-Host "Warnings may be expected before Phase 2 code/docs are applied. Review them manually." -ForegroundColor Yellow
    }

    Write-Host ""
    Write-Host "Recommended next checks:" -ForegroundColor Cyan
    Write-Host "1. Start PostgreSQL: docker compose up -d"
    Write-Host "2. Start backend: dotnet run --project backend/src/PrivateRag.Api/PrivateRag.Api.csproj"
    Write-Host "3. Start frontend: cd frontend; npm run dev"
    Write-Host "4. Re-run this script with -CheckHttpEndpoints"
    Write-Host "5. Manually verify uploads/deletes in the browser at http://localhost:3000"

}
finally {
    Pop-Location
}

if ($script:Failed -gt 0) {
    exit 1
}

exit 0
