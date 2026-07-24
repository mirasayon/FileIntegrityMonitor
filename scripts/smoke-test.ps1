$ErrorActionPreference = 'Stop'

$Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$Temp = Join-Path ([System.IO.Path]::GetTempPath()) ("fim-smoke-" + [Guid]::NewGuid())
New-Item -ItemType Directory -Path (Join-Path $Temp 'monitored') -Force | Out-Null
Copy-Item (Join-Path $Root 'config/fimconfig.example.json') (Join-Path $Temp 'fimconfig.json')
"trusted" | Set-Content (Join-Path $Temp 'important.conf')

try {
    Push-Location $Temp
    dotnet run --project (Join-Path $Root 'src/Fim/Fim.csproj') -- init --config (Join-Path $Temp 'fimconfig.json')
    "alpha" | Set-Content (Join-Path $Temp 'monitored/test.txt')

    dotnet run --project (Join-Path $Root 'src/Fim/Fim.csproj') -- scan --config (Join-Path $Temp 'fimconfig.json')
    if ($LASTEXITCODE -ne 2) {
        throw "Expected scan exit code 2 after file creation, got $LASTEXITCODE"
    }

    dotnet run --project (Join-Path $Root 'src/Fim/Fim.csproj') -- scan --accept --config (Join-Path $Temp 'fimconfig.json')
    "beta" | Set-Content (Join-Path $Temp 'monitored/test.txt')

    dotnet run --project (Join-Path $Root 'src/Fim/Fim.csproj') -- scan --config (Join-Path $Temp 'fimconfig.json')
    if ($LASTEXITCODE -ne 2) {
        throw "Expected scan exit code 2 after modification, got $LASTEXITCODE"
    }

    dotnet run --project (Join-Path $Root 'src/Fim/Fim.csproj') -- verify-log --config (Join-Path $Temp 'fimconfig.json')
    Write-Host 'Smoke test passed.' -ForegroundColor Green
}
finally {
    Pop-Location
    Remove-Item $Temp -Recurse -Force -ErrorAction SilentlyContinue
}
