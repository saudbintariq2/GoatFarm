# Create or reset production Identity admins against a PostgreSQL database (Identity hashes, Admin role, lock dev placeholder).
#
# Get DATABASE_PUBLIC_URL from Railway → Postgres → Connect → Public URL, then run:
#   .\scripts\seed-production-admins.ps1 -DatabaseUrl "postgresql://user:pass@host:port/railway"
#
# Optional passwords (default matches appsettings.Production admin emails):
param(
    [Parameter(Mandatory)]
    [string]$DatabaseUrl,
    [string]$AdminEmail = "saudbintariq@gmail.com",
    [string]$AdminPassword = "Tiptoptip@1",
    [string]$Admin2Email = "shazib786@gmail.com",
    [string]$Admin2Password = "Shazib@Sandeel2026",
    [string]$Admin2Name = "Shazib"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$web = Join-Path $root "src\GoatFarm.Web\GoatFarm.Web.csproj"

$env:ASPNETCORE_ENVIRONMENT = "Production"
$env:DATABASE_PUBLIC_URL = $DatabaseUrl
$env:ADMIN_EMAIL = $AdminEmail
$env:ADMIN_PASSWORD = $AdminPassword
$env:ADMIN2_EMAIL = $Admin2Email
$env:ADMIN2_PASSWORD = $Admin2Password
$env:ADMIN2_NAME = $Admin2Name
$env:Seed__ResetAdminPassword = "true"
$env:Security__AllowSeedAdminLogin = "false"

Write-Host "Running production bootstrap (migrations + admin seed) against remote DB ..."
Push-Location $root
try {
    dotnet run --project $web -c Release -- --initialize-only
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host "Done. Sign in at https://app.sandeelfarms.com/ with $AdminEmail"
} finally {
    Pop-Location
}