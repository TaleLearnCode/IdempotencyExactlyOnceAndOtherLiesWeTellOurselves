<#
.SYNOPSIS
    Stops and removes the shared emulator containers (not an emulator you run yourself, such as the Windows Cosmos DB Emulator or a Service Bus emulator from the installer repo). Emulator data is not persisted, so this resets everything.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
docker compose --profile azurite --profile cosmos --profile servicebus -f (Join-Path $PSScriptRoot 'docker-compose.yml') down
