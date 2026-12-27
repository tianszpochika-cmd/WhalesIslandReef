#requires -Version 7.4
<#
.SYNOPSIS
A08-11 仅在新建本机副本重测。依赖缓存须齐全，不下载、发布或装配实际账号和上游服务。
#>
param(
    [string]$NodeDirectory=(Join-Path $env:ProgramFiles 'nodejs'),
    [string]$EngineDirectory,
    [switch]$PlayerConsole,
    [ValidateRange(1024,65535)][int]$ConsolePort=3227,
    [ValidateRange(10,3600)][int]$ConsoleSeconds=900,
    [ValidateRange(5,900)][int]$SessionSeconds=900
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
if ($env:NODE_ENV -eq 'production') {throw 'Production disabled'}
$source=(Resolve-Path -LiteralPath "$PSScriptRoot/../..").Path
if ($env:DOCKER_HOST -or (docker context inspect --format '{{.Endpoints.docker.Host}}') -notlike 'npipe:*') {
    throw 'Local Docker Desktop only'
}
if (!$EngineDirectory) { $EngineDirectory=Join-Path $source 'server/node_modules/@prisma/engines' }
if (!(Test-Path -LiteralPath $EngineDirectory -PathType Container)) {
    throw 'Use -EngineDirectory to select the verified offline Prisma 6.19.3 Windows engine pair'
}
$engines=(Resolve-Path -LiteralPath $EngineDirectory).Path
$node=(Resolve-Path -LiteralPath "$NodeDirectory/node.exe").Path
$npm=(Resolve-Path -LiteralPath "$NodeDirectory/npm.cmd").Path
$project="wir-identity-$([guid]::NewGuid().ToString('N'))"
$temp=[IO.Path]::TrimEndingDirectorySeparator((Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName)
$root=Join-Path $temp $project
$compose=Join-Path $root "ops/docker/server-test.yaml"
$prisma=Join-Path $root 'server/node_modules/prisma/build/index.js'
$envData=@{}
foreach ($key in 'NEXT_TELEMETRY_DISABLED','WIR_CONSOLE_PORT','WIR_CONSOLE_SECONDS','WIR_SESSION_SECONDS','PATH','NODE_ENV','CHECKPOINT_DISABLE','DATABASE_URL','WIR_ID_TEST','WIR_LAB_SECRET',
    'PRISMA_ENGINES_MIRROR','PRISMA_SCHEMA_ENGINE_BINARY','PRISMA_QUERY_ENGINE_LIBRARY',
    'PRISMA_GENERATE_SKIP_AUTOINSTALL','DOTNET_CLI_HOME','DOTNET_NOLOGO','DOTNET_CLI_TELEMETRY_OPTOUT',
    'npm_config_offline','npm_config_audit','npm_config_fund','npm_config_logs_dir','npm_config_update_notifier') {
    $envData[$key]=[Environment]::GetEnvironmentVariable($key)
}
function Invoke-IdentityCompose {
    docker compose --env-file "$root/empty.env" -f $compose --project-name $project @args
}
function Copy-IdentityInput([string]$Name) {
    $file=Join-Path $source $Name
    $dest=Join-Path $root $Name
    [void][IO.Directory]::CreateDirectory((Split-Path $dest -Parent))
    Copy-Item -LiteralPath $file -Destination $dest -Recurse
}
$started=$false
New-Item -ItemType Directory -Path $root | Out-Null
Push-Location -LiteralPath $root
try {
    foreach ($entry in 'contracts','ops/docker/server-test.yaml','tools/contract-check/requests.json',
        'tools/contract-check/replies.json','server/package.json','server/package-lock.json',
        'server/tsconfig.json','server/src','server/db','server/tests/contract.cjs',
        'server/tests/identity/local-lab.cjs','server/tests/identity/flows.cjs',
        'server/tests/identity/GameProbe.cs','server/tests/identity/GameProbe.csproj.in',
        'game/Assets/Scripts/Agent/HarborGatewayClient.cs','game/Assets/Scripts/Agent/AgentCore/LLMClient.cs',
        'game/Assets/Scripts/Agent/AgentCore/AgentModels.cs','game/Assets/Scripts/Systems/Crew',
        'web/package.json','web/package-lock.json','web/tsconfig.json','web/types','web/scripts',
        'web/tests/contracts.ts','web/tests/identity.ts') {
        Copy-IdentityInput $entry
    }
    if ($PlayerConsole) {
        foreach ($entry in 'server/tests/identity/console.cjs','web/console/package.json','web/console/package-lock.json',
            'web/console/tsconfig.json','web/console/next.config.mjs','web/console/pages','web/console/public',
            'web/console/styles','web/console/tests','web/console/ui') {
            Copy-IdentityInput $entry
        }
    }
    Rename-Item -LiteralPath "$root/server/tests/identity/GameProbe.csproj.in" -NewName 'GameProbe.csproj'
    New-Item -ItemType File -Path "$root/empty.env" | Out-Null
    New-Item -ItemType Directory -Path "$root/local-feed" | Out-Null
    $env:PATH="$NodeDirectory;$env:PATH"
    $env:PRISMA_SCHEMA_ENGINE_BINARY="$engines/schema-engine-windows.exe"
    $env:PRISMA_QUERY_ENGINE_LIBRARY="$engines/query_engine-windows.dll.node"
    if ((Get-FileHash $env:PRISMA_SCHEMA_ENGINE_BINARY).Hash -ne 'F2B48E3CE8DE8712C9DCE6C71F952BEC383FA472830B91BCA8E64B4B51BF0DD7' -or
        (Get-FileHash $env:PRISMA_QUERY_ENGINE_LIBRARY).Hash -ne '263946105F428384D2318DC3241B85B1C3DD98FBB1BFAC62D3E81F513AB35897') {
        throw 'Unverified offline engine build'
    }
    $env:PRISMA_ENGINES_MIRROR='http://127.0.0.1:1'
    $env:PRISMA_GENERATE_SKIP_AUTOINSTALL='1'
    $env:CHECKPOINT_DISABLE='1'
    $env:DOTNET_NOLOGO='1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    $env:DOTNET_CLI_HOME="$root/dotnet-home"
    $env:npm_config_offline='true'
    $env:npm_config_audit='false'
    $env:npm_config_fund='false'
    $env:npm_config_update_notifier='false'
    $env:npm_config_logs_dir="$root/npm-logs"
    $env:NODE_ENV='test'
    [Environment]::SetEnvironmentVariable('DATABASE_URL',[System.Management.Automation.Language.NullString]::Value)
    & $node -v
    & $npm --version
    dotnet --version
    Set-Location -LiteralPath "$root/web"
    & $npm ci --ignore-scripts --offline --no-audit --no-fund
    & $npm test
    & "$root/web/node_modules/.bin/tsc.cmd" --noEmit false --outDir ./build-tests
    if ($PlayerConsole) {
        Set-Location -LiteralPath "$root/web/console"
        $env:NEXT_TELEMETRY_DISABLED='1'
        $env:WIR_CONSOLE_PORT=$ConsolePort
        $env:WIR_CONSOLE_SECONDS=$ConsoleSeconds
        $env:WIR_SESSION_SECONDS=$SessionSeconds
        & $npm ci --ignore-scripts --offline --no-audit --no-fund
        & $npm test
        & $npm run typecheck
        [Environment]::SetEnvironmentVariable('NODE_ENV',[System.Management.Automation.Language.NullString]::Value)
        try { & $npm run build } finally { $env:NODE_ENV='test' }
    }
    Set-Location -LiteralPath "$root/server"
    & $npm ci --ignore-scripts --offline --no-audit --no-fund
    & $npm run build
    & $node tests/contract.cjs
    & $node $prisma generate --schema db/schema.prisma
    dotnet build ./tests/identity/GameProbe.csproj -c Release --source "$root/local-feed"
    $env:WIR_ID_TEST=$project
    $env:WIR_LAB_SECRET=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    $started=$true
    Invoke-IdentityCompose up -d --pull never --no-build --wait --wait-timeout 90 db
    $port=Invoke-IdentityCompose port db 5432
    if ($port -notmatch '^127\.0\.0\.1:[1-9]\d{0,4}$') {throw 'Expected private loopback'}
    Invoke-IdentityCompose exec -T db createdb -U wir wir_identity
    Invoke-IdentityCompose exec -T db psql -U wir -d wir_identity -Atc 'SHOW server_version'
    $env:DATABASE_URL="postgresql://wir:$($env:WIR_LAB_SECRET)@$port/wir_identity"
    & $node $prisma migrate deploy --schema db/schema.prisma
    if ($PlayerConsole) {
        & $node --test --test-reporter=tap ./tests/identity/console.cjs
    } else {
        & $node --test --test-reporter=tap --test-timeout=60000 ./tests/identity/flows.cjs
    }
} finally {
    try {
        if ($started) {
            Invoke-IdentityCompose down --volumes
            $left=docker ps --all --filter "label=com.docker.compose.project=$project" --format "{{.ID}}"
            $vols=docker volume ls --filter "label=com.docker.compose.project=$project" --format "{{.Name}}"
            $nets=docker network ls --filter "label=com.docker.compose.project=$project" --format "{{.ID}}"
            if ($left -or $vols -or $nets) { throw 'Incomplete lab cleanup' }
            Write-Output 'Test project cleaned. No containers, volumes or networks remain.'
        }
    } finally {
        Pop-Location
        foreach ($key in $envData.Keys) {
            if ($null -eq $envData[$key]) {
                [Environment]::SetEnvironmentVariable($key,[System.Management.Automation.Language.NullString]::Value)
            } else {
                [Environment]::SetEnvironmentVariable($key,$envData[$key])
            }
        }
        $resolved=(Get-Item -LiteralPath $root).FullName
        if ($resolved -ne [IO.Path]::GetFullPath($root) -or (Split-Path $resolved -Parent) -ne $temp -or (Split-Path $resolved -Leaf) -ne $project) {
            throw 'Unexpected cleanup path'
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

