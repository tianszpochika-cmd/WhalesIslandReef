#requires -Version 7.4
<#
.SYNOPSIS
在全新副本运行 A08-07/08/09/10/15。仅使用本机 Docker 的独立 Compose 项目。
#>
param(
    [string]$NodeDirectory = (Join-Path $env:ProgramFiles 'nodejs'),
    [switch]$BuildOnly,
    [switch]$Storage,
    [switch]$Billing,
    [switch]$Auth,
    [switch]$Worker
)
$suites = @()
if ($Auth) { $suites += 'auth-local' }
if ($Billing) { $suites += 'billing-ledger' }
if ($Worker) { $suites += 'worker-daily' }
if ($BuildOnly -and ($Storage -or $suites.Count)) { throw 'BuildOnly excludes database tests.' }
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$server = (Resolve-Path -LiteralPath "$PSScriptRoot/../../server").Path
$compose = (Resolve-Path -LiteralPath "$PSScriptRoot/../docker/server-test.yaml").Path
$id = "wir-lab-$([guid]::NewGuid().ToString('N'))"
$temp = [IO.Path]::TrimEndingDirectorySeparator((Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName)
$work = Join-Path $temp $id
$envBefore = @{}
foreach ($key in 'PATH','WIR_LAB_SECRET','WIR_CACHE_PORT','DATABASE_URL','REDIS_URL','CHECKPOINT_DISABLE') {
    $envBefore[$key] = [Environment]::GetEnvironmentVariable($key)
}

function Invoke-LabCompose {
    docker compose --env-file "$work/.env" --project-name $id -f $compose @args
}

function Get-LabPort([string]$service, [int]$port) {
    $endpoint = Invoke-LabCompose port $service $port
    if ($endpoint -notmatch '^127\.0\.0\.1:(\d+)$') { throw "Unexpected binding $endpoint" }
    return [int]$Matches[1]
}

New-Item -ItemType Directory -Path $work | Out-Null
Push-Location -LiteralPath $work
$started = $false
try {
    $env:PATH = "$NodeDirectory;$env:PATH"
    $env:DATABASE_URL = $env:REDIS_URL = $env:WIR_CACHE_PORT = $env:WIR_LAB_SECRET = $null
    $env:CHECKPOINT_DISABLE = '1'
    foreach ($name in 'package.json','package-lock.json','tsconfig.json','src','db') {
        Copy-Item -LiteralPath (Join-Path $server $name) -Destination $work -Recurse
    }
    Copy-Item -LiteralPath "$PSScriptRoot/probe-server.cjs" -Destination $work
    New-Item -ItemType File -Path "$work/.env" | Out-Null
    $node = (Resolve-Path -LiteralPath "$NodeDirectory/node.exe").Path
    $npm = (Resolve-Path -LiteralPath "$NodeDirectory/npm.cmd").Path
    Write-Output "Node $node $(& $node -v), npm $(& $npm -v)"
    Write-Output "package-lock.json SHA256 $((Get-FileHash ./package-lock.json).Hash)"
    & $npm ci --ignore-scripts --no-audit --no-fund --prefer-offline
    & $npm run build
    if ($BuildOnly) {
        & $node probe-server.cjs
        return
    }
    if ($env:DOCKER_HOST -or (docker context inspect --format '{{.Endpoints.docker.Host}}') -notlike 'npipe:*') {
        throw 'Use a local Docker Desktop context with no DOCKER_HOST override.'
    }
    docker compose version
    $env:WIR_LAB_SECRET = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    Write-Output "Project $id"
    $started = $true
    Invoke-LabCompose up -d --wait --wait-timeout 90
    $dbPort = Get-LabPort db 5432
    $env:WIR_CACHE_PORT = Get-LabPort cache 6379
    Write-Output "PostgreSQL 127.0.0.1:$dbPort"
    Invoke-LabCompose exec -T db psql -U wir -d wir_lab -Atc 'SHOW server_version'
    Invoke-LabCompose exec -T cache redis-server --version
    $env:REDIS_URL = "redis://:$($env:WIR_LAB_SECRET)@127.0.0.1:$($env:WIR_CACHE_PORT)"
    $env:DATABASE_URL = "postgresql://wir:$($env:WIR_LAB_SECRET)@127.0.0.1:$dbPort/wir_lab"
    & $node probe-server.cjs
    if ($Storage -or $suites.Count) {
        # 当前副本完全独立，所有迁移与恢复都在一次性 PostgreSQL 内执行。
        $prisma = "$work/node_modules/.bin/prisma.cmd"
        & $npm run db:validate
        & $npm run db:generate
    }
    if ($Storage) {
        Invoke-LabCompose exec -T db createdb -U wir wir_upgrade
        $current = $env:DATABASE_URL
        $env:DATABASE_URL = $current.Replace('/wir_lab', '/wir_upgrade')
        New-Item -ItemType Directory -Path ./v1/migrations | Out-Null
        Copy-Item ./db/schema.prisma ./v1/
        Copy-Item ./db/migrations/migration_lock.toml ./v1/migrations/
        Copy-Item ./db/migrations/20261226000100_accounts ./v1/migrations/ -Recurse
        & $prisma migrate deploy --schema v1/schema.prisma
        $insert = "INSERT INTO users (nickname,status) VALUES ('before-ledger','disabled')"
        Invoke-LabCompose exec -T db psql -U wir -d wir_upgrade -v ON_ERROR_STOP=1 -c $insert
        & $npm run db:deploy
        $env:DATABASE_URL = $current
        & $npm run db:deploy
        & $npm run db:deploy
        & $prisma migrate diff --from-schema-datasource db/schema.prisma --to-schema-datamodel db/schema.prisma --exit-code
        Invoke-LabCompose cp ./db/seed-lab.sql db:/tmp/seed.sql
        foreach ($i in 1,2) {
            Invoke-LabCompose exec -T db psql -U wir -d wir_lab -v ON_ERROR_STOP=1 -f /tmp/seed.sql
        }
        Invoke-LabCompose restart db
        Invoke-LabCompose up -d --wait --wait-timeout 90
        # Docker 可能在重启后重新分配端口。
        $dbPort = Get-LabPort db 5432
        $env:DATABASE_URL = "postgresql://wir:$($env:WIR_LAB_SECRET)@127.0.0.1:$dbPort/wir_lab"
        Invoke-LabCompose exec -T db pg_dump -Fc -U wir -d wir_lab -f /tmp/wir.dump
        Invoke-LabCompose exec -T db createdb -U wir wir_restore
        Invoke-LabCompose exec -T db pg_restore -U wir -d wir_restore --exit-on-error /tmp/wir.dump
        & $node db/test-storage.cjs
    }
    $labUrl = $env:DATABASE_URL
    foreach ($suite in $suites) {
        # 同一轮内也不共享表或测试数据。库名仅从本脚本的固定清单取值。
        $database = "wir_" + $suite.Split('-')[0]
        Invoke-LabCompose exec -T db createdb -U wir $database
        $env:DATABASE_URL = $labUrl.Replace('/wir_lab', "/$database")
        New-Item -ItemType Directory -Path ./tests -Force | Out-Null
        Copy-Item -LiteralPath "$server/tests/$suite.cjs" -Destination ./tests
        & $npm run db:deploy
        & $node --test "tests/$suite.cjs"
    }
} finally {
    try {
        if ($started) {
            # 只清理本次随机项目及其新卷，禁止全局 prune 或复用其他项目。
            Invoke-LabCompose down --volumes
        }
    } finally {
        Pop-Location
        foreach ($key in $envBefore.Keys) {
            # PowerShell 可将 $null 隐式转换为空字符串，须区分变量缺失和空值。
            if ($null -eq $envBefore[$key]) {
                [Environment]::SetEnvironmentVariable($key, [System.Management.Automation.Language.NullString]::Value)
            } else {
                [Environment]::SetEnvironmentVariable($key, $envBefore[$key])
            }
        }
        $resolved = (Get-Item -LiteralPath $work).FullName
        if ((Split-Path $resolved -Parent) -ne $temp -or (Split-Path $resolved -Leaf) -ne $id) {
            throw "Unexpected cleanup path $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
