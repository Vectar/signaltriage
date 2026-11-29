[CmdletBinding()]
param(
    [string]$AiEndpoint = "https://api.openai.com/v1",
    [string]$AiModel = "gpt-6-luna",
    [ValidateSet("US", "EU", "")]
    [string]$NewRelicRegion,
    [string]$NewRelicAccountId,
    [string]$NewRelicServiceName = "signaltriage"
)

$ErrorActionPreference = "Stop"

function Read-RequiredSecret([string]$Prompt) {
    Write-Host "$Prompt (paste/type the value, then press Enter)"
    $value = Read-Host
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw "$Prompt is required."
    }
    return $value
}

function Set-UserEnvironmentVariable([string]$Name, [string]$Value) {
    $currentValue = [Environment]::GetEnvironmentVariable($Name, [EnvironmentVariableTarget]::User)
    if ($currentValue -ne $Value) {
        [Environment]::SetEnvironmentVariable($Name, $Value, [EnvironmentVariableTarget]::User)
    }
    Set-Item -Path "Env:$Name" -Value $Value
}

$userEnvironment = [Environment]::GetEnvironmentVariables([EnvironmentVariableTarget]::User)
if ($NewRelicServiceName -eq "signaltriage" -and
    -not [string]::IsNullOrWhiteSpace([string]$userEnvironment["OTEL_SERVICE_NAME"])) {
    $NewRelicServiceName = [string]$userEnvironment["OTEL_SERVICE_NAME"]
}

$aiApiKey = [string]$userEnvironment["Ai__ApiKey"]
if ([string]::IsNullOrWhiteSpace($aiApiKey)) {
    $aiApiKey = Read-RequiredSecret "AI API key"
}

$newRelicApiKey = [string]$userEnvironment["NewRelic__ApiKey"]
if ([string]::IsNullOrWhiteSpace($newRelicApiKey)) {
    $newRelicApiKey = Read-RequiredSecret "New Relic license/API key"
}

if ([string]::IsNullOrWhiteSpace($NewRelicRegion)) {
    $NewRelicRegion = [string]$userEnvironment["NewRelic__Region"]
}
if ([string]::IsNullOrWhiteSpace($NewRelicRegion)) {
    $NewRelicRegion = Read-Host "New Relic region (US or EU; default US)"
    if ([string]::IsNullOrWhiteSpace($NewRelicRegion)) { $NewRelicRegion = "US" }
    $NewRelicRegion = $NewRelicRegion.ToUpperInvariant()
}
if ($NewRelicRegion -notin @("US", "EU")) {
    throw "NewRelicRegion must be US or EU."
}
if ([string]::IsNullOrWhiteSpace($NewRelicAccountId)) {
    $NewRelicAccountId = [string]$userEnvironment["NewRelic__AccountId"]
}
if ([string]::IsNullOrWhiteSpace($NewRelicAccountId)) {
    $NewRelicAccountId = Read-Host "New Relic account ID"
}
if ([string]::IsNullOrWhiteSpace($NewRelicAccountId)) {
    throw "NewRelicAccountId is required."
}

$otlpHost = if ($NewRelicRegion -eq "EU") {
    "https://otlp.eu01.nr-data.net"
}
else {
    "https://otlp.nr-data.net"
}

$variables = @{
    Ai__Endpoint = $AiEndpoint
    Ai__ApiKey = $aiApiKey
    Ai__Model = $AiModel
    NewRelic__ApiKey = $newRelicApiKey
    NewRelic__Region = $NewRelicRegion
    NewRelic__AccountId = $NewRelicAccountId
    OTEL_SERVICE_NAME = $NewRelicServiceName
    OTEL_EXPORTER_OTLP_ENDPOINT = $otlpHost
    OTEL_EXPORTER_OTLP_HEADERS = "api-key=$newRelicApiKey"
    OTEL_EXPORTER_OTLP_PROTOCOL = "http/protobuf"
    OTEL_TRACES_EXPORTER = "otlp"
    OTEL_METRICS_EXPORTER = "otlp"
    OTEL_LOGS_EXPORTER = "none"
}

foreach ($variable in $variables.GetEnumerator()) {
    Set-UserEnvironmentVariable $variable.Key $variable.Value
}

Write-Host "SignalTriage environment variables saved as Windows user variables and assigned to this process."
Write-Host "AI endpoint: $AiEndpoint"
Write-Host "AI model: $AiModel"
Write-Host "New Relic OTLP endpoint: $otlpHost"
Write-Host ""
Write-Host "Start the app in this same window (new terminals also inherit these values):"
Write-Host "  dotnet run --project SignalTriage.Api"
