[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$AppPath,
    [Parameter(Mandatory=$true)][string]$ConnectionStringFile,
    [Parameter(Mandatory=$true)][string]$KeyRingPath
)
$ErrorActionPreference = 'Stop'
$assembly = Join-Path $AppPath 'Argus.Web.dll'
if (!(Test-Path -LiteralPath $assembly -PathType Leaf)) { throw 'Published Argus assembly not found.' }
if (!(Test-Path -LiteralPath $ConnectionStringFile -PathType Leaf)) { throw 'Protected setup connection file not found.' }
$previousConnection = $env:ConnectionStrings__DefaultConnectionFile
$previousEnvironment = $env:ASPNETCORE_ENVIRONMENT
$previousDotnetEnvironment = $env:DOTNET_ENVIRONMENT
$previousDemoSeed = $env:Demo__SeedData
$previousKeyRing = $env:Authentication__KeyRingPath
try {
    $env:ConnectionStrings__DefaultConnectionFile = (Resolve-Path -LiteralPath $ConnectionStringFile).Path
    $env:ASPNETCORE_ENVIRONMENT = 'Production'
    $env:DOTNET_ENVIRONMENT = 'Production'
    $env:Demo__SeedData = 'false'
    $env:Authentication__KeyRingPath = $KeyRingPath
    # Fresh setup prompts in the inherited terminal for admin's password and confirmation.
    # Existing admin credentials are preserved without prompting. For unattended setup,
    # explicitly provision Authentication__InitialAdminPasswordFile instead.
    # Setup requires schema privileges; never persist setup credentials in IIS.
    & dotnet $assembly --initialize-database
    if ($LASTEXITCODE -ne 0) { throw 'Argus database initialization failed.' }
    Write-Output 'Argus schema and reference data initialized. Configure a separate least-privilege runtime identity.'
}
finally {
    $env:ConnectionStrings__DefaultConnectionFile = $previousConnection
    $env:ASPNETCORE_ENVIRONMENT = $previousEnvironment
    $env:DOTNET_ENVIRONMENT = $previousDotnetEnvironment
    $env:Demo__SeedData = $previousDemoSeed
    $env:Authentication__KeyRingPath = $previousKeyRing
}
