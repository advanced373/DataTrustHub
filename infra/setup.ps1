<#
.SYNOPSIS
    One-time, idempotent setup of the DataTrustHub production resources (ADR-0021).

.DESCRIPTION
    Finishes what the portal did not set on the existing production resources, with the Azure CLI only:
      - a system-assigned managed identity on the API (the WebApp needs none: its only secret is the
        client key below);
      - the API's app settings: SQL connection string (managed identity, no password), JWT signing key;
        existing settings, such as the Application Insights ones, are kept;
      - the client key shared by both apps (ADR-0026), so that the API trusts the browser address the
        WebApp sends on register: one random key written to the API's Registration__TrustedClientKey
        and to the WebApp's Api__ClientKey in the same run, only when either app lacks it, or with
        -RotateClientKey. Its value is never read back, so when only one app holds it, a new key is
        generated and written to both;
      - the admin seed (AdminSeed__Email, AdminSeed__Password), only when asked for with -SeedAdmin:
        the first admin is seeded once, then the owner removes both settings (ADR-0022). Without
        -SeedAdmin the admin seed is neither asked for nor written, and existing values are kept;
      - the WebApp's Api__BaseUrl, read from the API's default host name, and its Api__ClientKey;
      - FTP and basic publishing credentials (SCM and FTP) disabled on both apps;
      - the health check path on both apps, only when their App Service plan is on a paid tier: on the
        Free tier (F1) it is skipped (see ADR-0024), because its pings keep both apps awake and spend
        the plan's daily CPU quota; it is applied once the plan moves to a paid tier;
      - the SQL firewall rule that lets Azure services reach the server;
      - what the API needs to send the registration emails with Azure Communication Services (ADR-0027):
        an Email Communication Services resource, its Azure-managed domain, a Communication Services
        resource linked to that domain (all with data location Europe), the role Communication and
        Email Service Owner for the API's managed identity on the Communication Services resource,
        and the API's Email__Endpoint, Email__SenderAddress and Email__SignInUrl, read from Azure.
        First it registers the subscription for the resource provider Microsoft.Communication, if it
        is not registered yet (az registers it on create only, not on list).
        It needs the Azure CLI extension 'communication' and says how to add it when it is missing.
    Running it twice gives the same end state: every step reads the current state first and changes
    only what differs. After each change it reads the value back and stops with an error naming the
    step if Azure does not hold it. It never prints a secret value.

.PARAMETER WhatIf
    Dry run: prints every az command that would change Azure, with secrets masked, and changes nothing.
    Signed in, a step at which a real run would stop (an empty App Service plan id or tier) is warned
    about, listed in the summary, and the dry run exits with code 1.

.PARAMETER Force
    Skips the confirmation prompt.

.PARAMETER RotateJwtSecret
    Generates a new JWT signing key even if one exists. This signs out every user.

.PARAMETER RotateClientKey
    Generates a new client key and writes it to both apps even if both hold one (ADR-0026). Until both
    apps have restarted with it, the API may partition sign-ups by the WebApp's address.

.PARAMETER SeedAdmin
    Asks for the admin seed e-mail address and password and writes both settings, overwriting
    existing values: for the first admin, or to recover access (ADR-0022). In a dry run both are
    planned masked and nothing is asked.

.EXAMPLE
    .\infra\setup.ps1 -WhatIf
    .\infra\setup.ps1

.EXAMPLE
    .\infra\setup.ps1 -SeedAdmin
    Seeds the first admin; after the API has seeded it, delete both AdminSeed settings (infra/README.md).
#>
[CmdletBinding()]
param(
    [string] $ResourceGroup = 'DataTrustHub',
    [string] $ApiAppName = 'datatrusthubapi',
    [string] $WebAppName = 'DataTrustHub',
    [string] $SqlServerName = 'datatrusthub',
    [string] $DatabaseName = 'datatrusthub',
    [string] $EmailServiceName = 'datatrusthub-email',
    [string] $CommunicationServiceName = 'datatrusthub-acs',
    [switch] $WhatIf,
    [switch] $Force,
    [switch] $RotateJwtSecret,
    [switch] $RotateClientKey,
    [switch] $SeedAdmin
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------------------------
$ConnectionStringSetting = 'ConnectionStrings__DefaultConnection'
$JwtSecretSetting = 'Jwt__Secret'
$AdminSeedEmailSetting = 'AdminSeed__Email'
$AdminSeedPasswordSetting = 'AdminSeed__Password'
$ApiBaseUrlSetting = 'Api__BaseUrl'
$ApiClientKeySetting = 'Registration__TrustedClientKey'
$WebAppClientKeySetting = 'Api__ClientKey'
$MaskedSettings = @($JwtSecretSetting, $AdminSeedEmailSetting, $AdminSeedPasswordSetting,
    $ApiClientKeySetting, $WebAppClientKeySetting)

$ConnectionStringFormat = 'Server=tcp:{0}.database.windows.net,1433;Database={1};' +
    'Authentication=Active Directory Managed Identity;Encrypt=True;Connect Timeout=60'
$ApiBaseUrlFormat = 'https://{0}'
$JwtSecretByteCount = 48
$ClientKeyByteCount = 48

$SystemAssignedIdentity = '[system]'
$SystemAssignedType = 'SystemAssigned'
$FtpsStateDisabled = 'Disabled'
$HealthCheckPath = '/health'
$FreeTier = 'Free'
$HealthCheckDecision = 'ADR-0024'
$BasicAuthPolicies = @('scm', 'ftp')
$BasicAuthDisabled = 'false'
$FirewallRuleName = 'AllowAllWindowsAzureIps'
$AzureServicesAddress = '0.0.0.0'
$ConfirmAnswer = 'yes'
$MaxInputAttempts = 3
$EmailPattern = '^[^@\s]+@[^@\s]+$'

# Registration emails with Azure Communication Services (ADR-0027)
$CommunicationExtension = 'communication'
$AddExtensionCommand = "az extension add --name $CommunicationExtension"
$CommunicationProviderNamespace = 'Microsoft.Communication'
$ProviderRegistered = 'Registered'
$GlobalLocation = 'global'
$EmailDataLocation = 'Europe'
$ManagedDomainName = 'AzureManagedDomain'
$ManagedDomainManagement = 'AzureManaged'
$EmailRoleName = 'Communication and Email Service Owner'
$ServicePrincipalType = 'ServicePrincipal'
$EmailEndpointSetting = 'Email__Endpoint'
$EmailSenderAddressSetting = 'Email__SenderAddress'
$EmailSignInUrlSetting = 'Email__SignInUrl'
$EmailEndpointFormat = 'https://{0}'
$EmailSenderAddressFormat = 'DoNotReply@{0}'
$EmailSignInUrlFormat = 'https://{0}/Account/Login'

$MaskedValue = '***'
$ApiHostPlaceholder = '<API default host name>'
$WebAppHostPlaceholder = '<WebApp default host name>'
$ApiPrincipalPlaceholder = '<API managed identity principal id>'
$CommunicationIdPlaceholder = '<Communication Services resource id>'
$CommunicationHostPlaceholder = '<Communication Services host name>'
$DomainIdPlaceholder = '<managed domain resource id>'
$SenderDomainPlaceholder = '<managed domain sender domain>'
$SubscriptionPlaceholder = '<not signed in>'
$SettingsFilePlaceholder = '@<temporary settings file>'
$SqlScriptPath = 'infra/sql/grant-roles.sql'
$PredictedStopExitCode = 1

# State of the run
$script:IsSignedIn = $false
# False only in a dry run without the communication extension or with the resource provider
# Microsoft.Communication not registered yet: the email resources are then not read
$script:CanReadCommunication = $true
$script:Changes = New-Object System.Collections.Generic.List[string]
# Steps at which a real run would stop, found by a signed-in dry run that still goes on
$script:PredictedStops = New-Object System.Collections.Generic.List[string]

# ---------------------------------------------------------------------------------------------
# Azure CLI helpers
# ---------------------------------------------------------------------------------------------

# Runs an az command and returns its exit code and output lines. Its stderr (warnings) is dropped.
function Invoke-Az {
    param([string[]] $Arguments)
    $ErrorActionPreference = 'Continue'
    $output = & az @Arguments 2>$null
    return [pscustomobject] @{ ExitCode = $LASTEXITCODE; Output = $output }
}

# Runs a read-only az command for the named step and returns its output lines; a successful read
# with no output means "not set". Only in a signed-out dry run is nothing read ($null is returned).
# A read that fails stops the script, so that a failed read is never taken for a missing setting.
function Invoke-AzRead {
    param([string] $Step, [string[]] $Arguments)
    if (-not $script:IsSignedIn) { return $null }
    $result = Invoke-Az $Arguments
    if ($result.ExitCode -ne 0) {
        throw ("Cannot read $Step (az exited with code $($result.ExitCode)). The script stopped here; " +
            'fix the cause and run it again.')
    }
    return $result.Output
}

# Runs an az command that changes Azure, or only prints it in dry-run mode.
# DisplayArguments replaces Arguments in the printed command, so that no secret is shown.
function Invoke-AzChange {
    param(
        [string] $Description,
        [string[]] $Arguments,
        [string[]] $DisplayArguments = $Arguments
    )
    $script:Changes.Add($Description)
    if ($WhatIf) {
        Write-Host ('  az ' + (Format-Arguments $DisplayArguments)) -ForegroundColor Yellow
        return
    }
    Write-Host "  $Description"
    $ErrorActionPreference = 'Continue'
    & az @Arguments --output none
    if ($LASTEXITCODE -ne 0) { throw "az failed: $Description" }
}

# After a real change, reads the changed value back with the step's own read (IsApplied) and stops
# the script if Azure does not hold the target value: az can exit 0 without changing anything.
# Nothing is read back in dry-run mode. The error names the step, never a value.
function Assert-ChangeApplied {
    param([string] $Description, [scriptblock] $IsApplied)
    if ($WhatIf) { return }
    if (& $IsApplied) { return }
    throw ("Azure does not hold the change '$Description': az reported success, but reading it back " +
        'shows a different value. The script stopped here; fix the cause and run it again.')
}

# Joins arguments for display, quoting the ones that contain spaces.
function Format-Arguments {
    param([string[]] $Arguments)
    $quoted = foreach ($argument in $Arguments) {
        if ($argument -match '\s') { '"' + $argument + '"' } else { $argument }
    }
    return ($quoted -join ' ')
}

# ---------------------------------------------------------------------------------------------
# Sign-in and confirmation
# ---------------------------------------------------------------------------------------------

# Checks that az is signed in and returns the subscription name.
# In dry-run mode a missing sign-in is allowed: the defaults and placeholders are used.
function Get-SignedInSubscription {
    $result = Invoke-Az @('account', 'show', '--query', 'name', '--output', 'tsv')
    if (($result.ExitCode -eq 0) -and $result.Output) {
        $script:IsSignedIn = $true
        return [string] $result.Output
    }
    if (-not $WhatIf) { throw 'The Azure CLI is not signed in. Run az login, then run this script again.' }
    Write-Warning 'The Azure CLI is not signed in: the dry run assumes nothing is set yet.'
    return $SubscriptionPlaceholder
}

# Asks the owner to confirm before anything changes, unless -Force or -WhatIf is given.
function Confirm-Run {
    param([string] $SubscriptionName)
    Write-Host "Subscription:   $SubscriptionName"
    Write-Host "Resource group: $ResourceGroup"
    if ($WhatIf) { Write-Host 'Dry run: nothing is changed. Commands that would change Azure:'; return }
    if ($Force) { return }
    $answer = Read-Host "Type '$ConfirmAnswer' to change these resources"
    if ($answer -ne $ConfirmAnswer) { throw 'Cancelled by the owner. Nothing was changed.' }
}

# ---------------------------------------------------------------------------------------------
# Managed identity
# ---------------------------------------------------------------------------------------------

# Enables the system-assigned managed identity on the API, if it is not enabled yet.
function Enable-ApiManagedIdentity {
    if (Test-ApiManagedIdentityEnabled) { return }
    $description = "Enable the system-assigned managed identity on $ApiAppName"
    Invoke-AzChange $description @(
        'webapp', 'identity', 'assign', '--resource-group', $ResourceGroup,
        '--name', $ApiAppName, '--identities', $SystemAssignedIdentity)
    Assert-ChangeApplied $description { Test-ApiManagedIdentityEnabled }
}

# Tells whether the API has a system-assigned managed identity.
function Test-ApiManagedIdentityEnabled {
    $identityType = Invoke-AzRead "the managed identity of $ApiAppName" @(
        'webapp', 'show', '--resource-group', $ResourceGroup,
        '--name', $ApiAppName, '--query', 'identity.type', '--output', 'tsv')
    return [bool] ($identityType -and ([string] $identityType).Contains($SystemAssignedType))
}

# ---------------------------------------------------------------------------------------------
# App settings
# ---------------------------------------------------------------------------------------------

# Returns the names of an app's settings (never their values).
function Get-AppSettingNames {
    param([string] $AppName)
    return @(Invoke-AzRead "the app setting names of $AppName" @(
        'webapp', 'config', 'appsettings', 'list', '--resource-group', $ResourceGroup,
        '--name', $AppName, '--query', '[].name', '--output', 'tsv'))
}

# Returns the value of one non-secret app setting, or $null when it does not exist.
function Get-AppSettingValue {
    param([string] $AppName, [string] $SettingName)
    $query = "[?name=='$SettingName'].value"
    $value = Invoke-AzRead "app setting $SettingName of $AppName" @(
        'webapp', 'config', 'appsettings', 'list', '--resource-group', $ResourceGroup,
        '--name', $AppName, '--query', $query, '--output', 'tsv')
    if ($value) { return [string] $value }
    return $null
}

# Generates a random key of the given number of bytes, base64-encoded: the JWT signing key or the client key.
function New-RandomKey {
    param([int] $ByteCount)
    $bytes = New-Object byte[] $ByteCount
    $generator = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $generator.GetBytes($bytes) } finally { $generator.Dispose() }
    return [Convert]::ToBase64String($bytes)
}

# Converts a secure string to plain text, for the settings file only.
function ConvertTo-PlainText {
    param([System.Security.SecureString] $SecureValue)
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($SecureValue)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

# Stops the script when a secret setting would be written without the app's setting names having
# been read. Only a signed-out dry run gets past without a read; it assumes nothing is set yet.
function Assert-SettingNamesRead {
    param([string] $SettingName)
    if ($script:IsSignedIn -or $WhatIf) { return }
    throw "Cannot decide whether $SettingName exists: the app settings were not read."
}

# Adds the JWT signing key to the settings if it is missing, or if a rotation is asked for.
# A new key signs out every user, so it is generated only after the setting names were read.
function Add-JwtSecretSetting {
    param([hashtable] $Settings, [string[]] $ExistingNames)
    if (($ExistingNames -contains $JwtSecretSetting) -and -not $RotateJwtSecret) { return }
    if (-not $RotateJwtSecret) { Assert-SettingNamesRead $JwtSecretSetting }
    if ($WhatIf) { $Settings[$JwtSecretSetting] = $MaskedValue; return }
    $Settings[$JwtSecretSetting] = New-RandomKey $JwtSecretByteCount
}

# Returns the client key to write to both apps (ADR-0026), or $null when both already hold it and no
# rotation is asked for. Its value is never read back from Azure, so a key held by one app only cannot be
# copied to the other: a new key is generated for both. Masked in a dry run.
function Get-NewClientKey {
    param([string[]] $ApiSettingNames, [string[]] $WebAppSettingNames)
    $bothHoldIt = ($ApiSettingNames -contains $ApiClientKeySetting) -and
        ($WebAppSettingNames -contains $WebAppClientKeySetting)
    if ($bothHoldIt -and -not $RotateClientKey) { return $null }
    if (-not $RotateClientKey) { Assert-SettingNamesRead $ApiClientKeySetting }
    if ($WhatIf) { return $MaskedValue }
    return New-RandomKey $ClientKeyByteCount
}

# Adds the client key to an app's settings under the given name, when one is to be written.
function Add-ClientKeySetting {
    param([hashtable] $Settings, [string] $SettingName, [string] $ClientKey)
    if ($ClientKey) { $Settings[$SettingName] = $ClientKey }
}

# Adds the admin seed to the settings, only when -SeedAdmin asks for it (ADR-0022): both values are
# read from the owner and overwrite existing ones. Without -SeedAdmin the admin seed is left as it is.
# The password is read as a secure string and never echoed.
function Add-AdminSeedSettings {
    param([hashtable] $Settings)
    if (-not $SeedAdmin) { return }
    if ($WhatIf) {
        $Settings[$AdminSeedEmailSetting] = $MaskedValue
        $Settings[$AdminSeedPasswordSetting] = $MaskedValue
        return
    }
    $Settings[$AdminSeedEmailSetting] = Read-AdminSeedEmail
    $Settings[$AdminSeedPasswordSetting] = Read-AdminSeedPassword
}

# Reads the admin seed e-mail address from the owner, asking again while it is empty or malformed.
function Read-AdminSeedEmail {
    for ($attempt = 1; $attempt -le $MaxInputAttempts; $attempt++) {
        $email = ([string] (Read-Host 'Admin seed e-mail address')).Trim()
        if ($email -match $EmailPattern) { return $email }
        Write-Warning 'The e-mail address is empty or malformed. Try again.'
    }
    throw "No valid admin seed e-mail address after $MaxInputAttempts attempts. The admin seed was not set."
}

# Reads the admin seed password twice as a secure string, asking again while it is empty or the
# two entries differ. The password is never echoed.
function Read-AdminSeedPassword {
    for ($attempt = 1; $attempt -le $MaxInputAttempts; $attempt++) {
        $password = Read-Host 'Admin seed password' -AsSecureString
        $confirmation = Read-Host 'Admin seed password (again)' -AsSecureString
        if ($password.Length -eq 0) { Write-Warning 'The password is empty. Try again.'; continue }
        if (Test-SecureStringsEqual $password $confirmation) { return $password }
        Write-Warning 'The two passwords differ. Try again.'
    }
    throw "No valid admin seed password after $MaxInputAttempts attempts. The admin seed was not set."
}

# Compares two secure strings without keeping their plain text longer than the comparison.
function Test-SecureStringsEqual {
    param([System.Security.SecureString] $First, [System.Security.SecureString] $Second)
    if ($First.Length -ne $Second.Length) { return $false }
    return [string]::Equals((ConvertTo-PlainText $First), (ConvertTo-PlainText $Second), [StringComparison]::Ordinal)
}

# Writes the settings to a temporary JSON file in the format az reads with --settings @file.
# A file avoids cmd.exe mangling special characters (az.cmd) and keeps secrets off the command line.
function Write-SettingsFile {
    param([hashtable] $Settings)
    $entries = foreach ($name in $Settings.Keys) {
        $value = $Settings[$name]
        if ($value -is [System.Security.SecureString]) { $value = ConvertTo-PlainText $value }
        [pscustomobject] @{ name = $name; value = [string] $value; slotSetting = $false }
    }
    $path = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName() + '.json')
    $json = ConvertTo-Json -InputObject @($entries)
    [IO.File]::WriteAllText($path, $json, (New-Object System.Text.UTF8Encoding $false))
    return $path
}

# Adds or updates the given settings of an app, keeping every other setting.
function Set-AppSettings {
    param([string] $AppName, [hashtable] $Settings)
    if ($Settings.Count -eq 0) { return }
    $names = @($Settings.Keys | Sort-Object)
    $description = "Set app settings on ${AppName}: " + ($names -join ', ')
    $baseArguments = @('webapp', 'config', 'appsettings', 'set', '--resource-group', $ResourceGroup,
        '--name', $AppName, '--settings')
    if ($WhatIf) {
        Invoke-AzChange $description @() ($baseArguments + $SettingsFilePlaceholder)
        Write-SettingsPreview $Settings $names
        return
    }
    $path = Write-SettingsFile $Settings
    try { Invoke-AzChange $description ($baseArguments + "@$path") }
    finally { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue }
    Assert-ChangeApplied $description { Test-AppSettingsApplied $AppName $Settings }
}

# Tells whether an app holds the given settings: a secret setting only has to exist (its value is
# never read back), a non-secret one must also have the given value.
function Test-AppSettingsApplied {
    param([string] $AppName, [hashtable] $Settings)
    $existingNames = Get-AppSettingNames $AppName
    foreach ($name in $Settings.Keys) {
        if ($existingNames -notcontains $name) { return $false }
        if ($MaskedSettings -contains $name) { continue }
        if ((Get-AppSettingValue $AppName $name) -ne [string] $Settings[$name]) { return $false }
    }
    return $true
}

# Prints the settings a dry run would write, with secrets and personal data masked.
function Write-SettingsPreview {
    param([hashtable] $Settings, [string[]] $Names)
    foreach ($name in $Names) {
        $value = $Settings[$name]
        if ($MaskedSettings -contains $name) { $value = $MaskedValue }
        Write-Host "      $name=$value" -ForegroundColor DarkYellow
    }
}

# Sets the API's connection string, JWT signing key, the client key (when one is to be written), the
# email settings that differ and, with -SeedAdmin, the admin seed; keeps every other setting.
function Set-ApiAppSettings {
    param([string[]] $ExistingNames, [string] $ClientKey, [hashtable] $EmailSettings)
    $settings = @{}
    $connectionString = $ConnectionStringFormat -f $SqlServerName, $DatabaseName
    if ((Get-AppSettingValue $ApiAppName $ConnectionStringSetting) -ne $connectionString) {
        $settings[$ConnectionStringSetting] = $connectionString
    }
    Add-JwtSecretSetting $settings $ExistingNames
    Add-ClientKeySetting $settings $ApiClientKeySetting $ClientKey
    Add-ChangedSettings $settings $ApiAppName $EmailSettings
    Add-AdminSeedSettings $settings
    Set-AppSettings $ApiAppName $settings
}

# Adds to the settings each non-secret target setting whose value on the app differs.
function Add-ChangedSettings {
    param([hashtable] $Settings, [string] $AppName, [hashtable] $TargetSettings)
    foreach ($name in $TargetSettings.Keys) {
        $value = [string] $TargetSettings[$name]
        if ((Get-AppSettingValue $AppName $name) -ne $value) { $Settings[$name] = $value }
    }
}

# Sets the WebApp's Api__BaseUrl to the API's default host name, read from Azure, and the client key
# (when one is to be written), in one change; keeps every other setting.
function Set-WebAppAppSettings {
    param([string] $ClientKey)
    $settings = @{}
    $baseUrl = $ApiBaseUrlFormat -f (Get-AppHostName $ApiAppName $ApiHostPlaceholder)
    if ((Get-AppSettingValue $WebAppName $ApiBaseUrlSetting) -ne $baseUrl) {
        $settings[$ApiBaseUrlSetting] = $baseUrl
    }
    Add-ClientKeySetting $settings $WebAppClientKeySetting $ClientKey
    Set-AppSettings $WebAppName $settings
}

# Reads an app's default host name; a dry run that reads nothing uses the placeholder.
function Get-AppHostName {
    param([string] $AppName, [string] $Placeholder)
    $hostName = Invoke-AzRead "the default host name of $AppName" @(
        'webapp', 'show', '--resource-group', $ResourceGroup,
        '--name', $AppName, '--query', 'defaultHostName', '--output', 'tsv')
    return Resolve-ReadValue $hostName "the default host name of $AppName" $Placeholder
}

# Returns a value read from Azure. When it is empty, a real run stops with an error naming the step and
# a dry run, which may not have read it or may only plan to create it, uses the placeholder.
function Resolve-ReadValue {
    param([object] $Value, [string] $Step, [string] $Placeholder)
    if ($Value) { return [string] (@($Value)[0]) }
    if (-not $WhatIf) { throw "Cannot read $Step." }
    return $Placeholder
}

# ---------------------------------------------------------------------------------------------
# Site configuration and publishing credentials
# ---------------------------------------------------------------------------------------------

# Reads one property of an app's site configuration.
function Get-SiteConfigValue {
    param([string] $AppName, [string] $Property)
    $value = Invoke-AzRead "site configuration $Property of $AppName" @(
        'webapp', 'config', 'show', '--resource-group', $ResourceGroup,
        '--name', $AppName, '--query', $Property, '--output', 'tsv')
    if ($value) { return [string] $value }
    return $null
}

# Disables FTP and FTPS on an app, if not disabled yet.
function Disable-Ftp {
    param([string] $AppName)
    if ((Get-SiteConfigValue $AppName 'ftpsState') -eq $FtpsStateDisabled) { return }
    $description = "Disable FTP on $AppName"
    Invoke-AzChange $description @('webapp', 'config', 'set', '--resource-group', $ResourceGroup,
        '--name', $AppName, '--ftps-state', $FtpsStateDisabled)
    Assert-ChangeApplied $description { (Get-SiteConfigValue $AppName 'ftpsState') -eq $FtpsStateDisabled }
}

# Returns the pricing tier (Free, Basic, ...) of the App Service plan an app belongs to, read from Azure.
# The Azure CLI holds the plan id in the web app's serverFarmId property. An empty plan id or tier is
# handled by Get-UnreadPlanTier.
function Get-AppServicePlanTier {
    param([string] $AppName)
    $planStep = "the App Service plan of $AppName"
    $planId = Invoke-AzRead $planStep @(
        'webapp', 'show', '--resource-group', $ResourceGroup,
        '--name', $AppName, '--query', 'serverFarmId', '--output', 'tsv')
    if (-not $planId) { return Get-UnreadPlanTier $planStep }
    $tierStep = "the pricing tier of the App Service plan of $AppName"
    $tier = Invoke-AzRead $tierStep @(
        'appservice', 'plan', 'show', '--ids', ([string] $planId), '--query', 'sku.tier', '--output', 'tsv')
    if (-not $tier) { return Get-UnreadPlanTier $tierStep }
    return [string] $tier
}

# Handles a plan id or tier that came back empty. A real run stops with an error naming the step.
# A signed-out dry run, which reads nothing, assumes the production tier, Free (like the placeholder
# for the API's host name). A signed-in dry run read an empty value, so a real run would stop here:
# it warns naming the step, records it for the summary and returns $null (tier unknown).
function Get-UnreadPlanTier {
    param([string] $Step)
    $message = "Cannot read $Step."
    if (-not $WhatIf) { throw $message }
    if (-not $script:IsSignedIn) { return $FreeTier }
    Write-Warning "$message A real run would stop here."
    $script:PredictedStops.Add($message)
    return $null
}

# Sets the App Service health check path of an app, if it differs. On the Free tier it is skipped
# (ADR-0024): its pings keep the apps awake and spend the plan's daily CPU quota. When a signed-in dry
# run cannot read the tier, nothing is planned: the warning already says a real run would stop.
function Set-HealthCheckPath {
    param([string] $AppName)
    $tier = Get-AppServicePlanTier $AppName
    if (-not $tier) { return }
    if ($tier -eq $FreeTier) {
        Write-Host "  Health check of $AppName skipped: its App Service plan is on the $FreeTier tier (see $HealthCheckDecision)."
        return
    }
    if ((Get-SiteConfigValue $AppName 'healthCheckPath') -eq $HealthCheckPath) { return }
    $description = "Set the health check path of $AppName to $HealthCheckPath"
    Invoke-AzChange $description @(
        'webapp', 'config', 'set', '--resource-group', $ResourceGroup, '--name', $AppName,
        '--generic-configurations', "healthCheckPath=$HealthCheckPath")
    Assert-ChangeApplied $description { (Get-SiteConfigValue $AppName 'healthCheckPath') -eq $HealthCheckPath }
}

# Disables basic publishing credentials (SCM and FTP) on an app, for each policy still allowing them.
function Disable-BasicPublishingCredentials {
    param([string] $AppName)
    foreach ($policy in $BasicAuthPolicies) {
        if ((Get-BasicPublishingCredentialsAllowed $AppName $policy) -eq $BasicAuthDisabled) { continue }
        $description = "Disable $policy basic publishing credentials on $AppName"
        Invoke-AzChange $description (
            @('resource', 'update') + (Get-PolicyArguments $AppName $policy) +
            @('--set', "properties.allow=$BasicAuthDisabled"))
        Assert-ChangeApplied $description {
            (Get-BasicPublishingCredentialsAllowed $AppName $policy) -eq $BasicAuthDisabled }
    }
}

# Returns the az arguments that name one basic publishing credentials policy of an app.
function Get-PolicyArguments {
    param([string] $AppName, [string] $Policy)
    return @('--resource-group', $ResourceGroup, '--namespace', 'Microsoft.Web',
        '--resource-type', 'basicPublishingCredentialsPolicies', '--parent', "sites/$AppName", '--name', $Policy)
}

# Reads whether one basic publishing credentials policy (scm or ftp) of an app still allows them.
function Get-BasicPublishingCredentialsAllowed {
    param([string] $AppName, [string] $Policy)
    return Invoke-AzRead "the $Policy basic publishing credentials policy of $AppName" (
        @('resource', 'show') + (Get-PolicyArguments $AppName $Policy) +
        @('--query', 'properties.allow', '--output', 'tsv'))
}

# ---------------------------------------------------------------------------------------------
# SQL firewall
# ---------------------------------------------------------------------------------------------

# Adds the firewall rule that lets Azure services reach the SQL server, if it is missing.
function Add-AzureServicesFirewallRule {
    if (Test-AzureServicesFirewallRuleExists) { return }
    $description = "Allow Azure services through the firewall of SQL server $SqlServerName"
    Invoke-AzChange $description @(
        'sql', 'server', 'firewall-rule', 'create', '--resource-group', $ResourceGroup,
        '--server', $SqlServerName, '--name', $FirewallRuleName,
        '--start-ip-address', $AzureServicesAddress, '--end-ip-address', $AzureServicesAddress)
    Assert-ChangeApplied $description { Test-AzureServicesFirewallRuleExists }
}

# Tells whether the SQL server has the firewall rule that lets Azure services in.
function Test-AzureServicesFirewallRuleExists {
    $ruleNames = @(Invoke-AzRead "the firewall rules of SQL server $SqlServerName" @(
        'sql', 'server', 'firewall-rule', 'list', '--resource-group', $ResourceGroup,
        '--server', $SqlServerName, '--query', '[].name', '--output', 'tsv'))
    return ($ruleNames -contains $FirewallRuleName)
}

# ---------------------------------------------------------------------------------------------
# Registration emails: Azure Communication Services (ADR-0027)
# ---------------------------------------------------------------------------------------------

# Checks that the Azure CLI has the communication extension, which every az communication command
# needs. A real run stops before changing anything and says how to add it. A signed-in dry run warns,
# lists it in the summary and plans the email resources as missing; a signed-out dry run checks nothing.
function Assert-CommunicationExtension {
    if (-not $script:IsSignedIn) { return }
    $result = Invoke-Az @('extension', 'show', '--name', $CommunicationExtension, '--query', 'name', '--output', 'tsv')
    if (($result.ExitCode -eq 0) -and $result.Output) { return }
    $message = "The Azure CLI extension '$CommunicationExtension' is missing. Add it with " +
        "'$AddExtensionCommand', then run this script again."
    if (-not $WhatIf) { throw $message }
    Write-Warning "$message A real run would stop here."
    $script:PredictedStops.Add($message)
    $script:CanReadCommunication = $false
}

# Registers the subscription for the Microsoft.Communication resource provider, if it is not registered
# yet: az registers a provider on create only, so the first az communication list would fail. It uses
# core az only, not the communication extension. --wait returns once the registration has finished.
# A dry run only plans the registration, so the subscription stays unregistered: it then reads no
# email resource (an az communication list would fail) and plans them all as missing.
function Register-CommunicationProvider {
    if (Test-CommunicationProviderRegistered) { return }
    $description = "Register the subscription for the resource provider $CommunicationProviderNamespace"
    Invoke-AzChange $description @(
        'provider', 'register', '--namespace', $CommunicationProviderNamespace, '--wait')
    if ($WhatIf) { $script:CanReadCommunication = $false }
    Assert-ChangeApplied $description { Test-CommunicationProviderRegistered }
}

# Tells whether the subscription is registered for the Microsoft.Communication resource provider.
# A signed-out dry run reads nothing, so the registration is planned.
function Test-CommunicationProviderRegistered {
    $state = Invoke-AzRead "the registration state of the resource provider $CommunicationProviderNamespace" @(
        'provider', 'show', '--namespace', $CommunicationProviderNamespace,
        '--query', 'registrationState', '--output', 'tsv')
    return ($state -eq $ProviderRegistered)
}

# Reads one property of the resource with the given name from an az communication list command, or
# returns $null when it does not exist. Nothing is read when the email resources cannot be read
# ($script:CanReadCommunication).
function Get-ListedResourceProperty {
    param([string] $Step, [string[]] $ListArguments, [string] $Name, [string] $Property)
    if (-not $script:CanReadCommunication) { return $null }
    $value = Invoke-AzRead $Step ($ListArguments + @('--query', "[?name=='$Name'].$Property", '--output', 'tsv'))
    if ($value) { return $value }
    return $null
}

# Reads one property of the Email Communication Services resource, or $null when it does not exist.
function Get-EmailServiceProperty {
    param([string] $Property)
    return Get-ListedResourceProperty "the Email Communication Services resource $EmailServiceName" @(
        'communication', 'email', 'list', '--resource-group', $ResourceGroup) $EmailServiceName $Property
}

# Reads one property of the Azure-managed domain, or $null when it (or its email service) does not exist.
function Get-ManagedDomainProperty {
    param([string] $Property)
    if (-not (Get-EmailServiceProperty 'id')) { return $null }
    return Get-ListedResourceProperty "the domain $ManagedDomainName of $EmailServiceName" @(
        'communication', 'email', 'domain', 'list', '--email-service-name', $EmailServiceName,
        '--resource-group', $ResourceGroup) $ManagedDomainName $Property
}

# Reads one property of the Communication Services resource, or $null when it does not exist.
function Get-CommunicationServiceProperty {
    param([string] $Property)
    return Get-ListedResourceProperty "the Communication Services resource $CommunicationServiceName" @(
        'communication', 'list', '--resource-group', $ResourceGroup) $CommunicationServiceName $Property
}

# Creates the Email Communication Services resource, if it does not exist yet.
function Add-EmailService {
    if (Get-EmailServiceProperty 'id') { return }
    $description = "Create the Email Communication Services resource $EmailServiceName"
    Invoke-AzChange $description @(
        'communication', 'email', 'create', '--name', $EmailServiceName, '--resource-group', $ResourceGroup,
        '--location', $GlobalLocation, '--data-location', $EmailDataLocation)
    Assert-ChangeApplied $description { [bool] (Get-EmailServiceProperty 'id') }
}

# Creates the Azure-managed domain of the email service, if it does not exist yet.
function Add-ManagedDomain {
    if (Get-ManagedDomainProperty 'id') { return }
    $description = "Create the Azure-managed domain of $EmailServiceName"
    Invoke-AzChange $description @(
        'communication', 'email', 'domain', 'create', '--domain-name', $ManagedDomainName,
        '--email-service-name', $EmailServiceName, '--resource-group', $ResourceGroup,
        '--location', $GlobalLocation, '--domain-management', $ManagedDomainManagement)
    Assert-ChangeApplied $description { [bool] (Get-ManagedDomainProperty 'id') }
}

# Creates the Communication Services resource, if it does not exist yet.
function Add-CommunicationService {
    if (Get-CommunicationServiceProperty 'id') { return }
    $description = "Create the Communication Services resource $CommunicationServiceName"
    Invoke-AzChange $description @(
        'communication', 'create', '--name', $CommunicationServiceName, '--resource-group', $ResourceGroup,
        '--location', $GlobalLocation, '--data-location', $EmailDataLocation)
    Assert-ChangeApplied $description { [bool] (Get-CommunicationServiceProperty 'id') }
}

# Links the Communication Services resource to the Azure-managed domain, if it is not linked yet.
function Connect-ManagedDomain {
    $domainId = Resolve-ReadValue (Get-ManagedDomainProperty 'id') `
        "the resource id of $ManagedDomainName" $DomainIdPlaceholder
    if (Test-ManagedDomainLinked $domainId) { return }
    $description = "Link $CommunicationServiceName to the Azure-managed domain of $EmailServiceName"
    Invoke-AzChange $description @(
        'communication', 'update', '--name', $CommunicationServiceName, '--resource-group', $ResourceGroup,
        '--linked-domains', $domainId)
    Assert-ChangeApplied $description { Test-ManagedDomainLinked $domainId }
}

# Tells whether the Communication Services resource is linked to the domain (resource ids compare
# case-insensitively). A domain only planned in a dry run is not linked.
function Test-ManagedDomainLinked {
    param([string] $DomainId)
    if ($DomainId -eq $DomainIdPlaceholder) { return $false }
    $linkedDomains = @(Get-CommunicationServiceProperty 'linkedDomains[]')
    return ($linkedDomains -contains $DomainId)
}

# Grants the API's managed identity the role that sends email on the Communication Services resource,
# if it does not have it yet. The identity is given by object id, so no Microsoft Graph lookup is needed.
function Grant-EmailSenderRole {
    $principalId = Resolve-ReadValue (Get-ApiPrincipalId) `
        "the managed identity of $ApiAppName" $ApiPrincipalPlaceholder
    $scope = Resolve-ReadValue (Get-CommunicationServiceProperty 'id') `
        "the resource id of $CommunicationServiceName" $CommunicationIdPlaceholder
    if (Test-EmailSenderRoleAssigned $principalId $scope) { return }
    $description = "Grant $ApiAppName the role $EmailRoleName on $CommunicationServiceName"
    Invoke-AzChange $description @(
        'role', 'assignment', 'create', '--assignee-object-id', $principalId,
        '--assignee-principal-type', $ServicePrincipalType, '--role', $EmailRoleName, '--scope', $scope)
    Assert-ChangeApplied $description { Test-EmailSenderRoleAssigned $principalId $scope }
}

# Reads the principal id of the API's system-assigned managed identity.
function Get-ApiPrincipalId {
    return Invoke-AzRead "the managed identity of $ApiAppName" @(
        'webapp', 'show', '--resource-group', $ResourceGroup,
        '--name', $ApiAppName, '--query', 'identity.principalId', '--output', 'tsv')
}

# Tells whether the principal holds the email role at the scope. A placeholder (a dry run planning the
# identity or the resource) holds nothing.
function Test-EmailSenderRoleAssigned {
    param([string] $PrincipalId, [string] $Scope)
    if (($PrincipalId -eq $ApiPrincipalPlaceholder) -or ($Scope -eq $CommunicationIdPlaceholder)) { return $false }
    $principalIds = @(Invoke-AzRead "the role assignments on $CommunicationServiceName" @(
        'role', 'assignment', 'list', '--scope', $Scope, '--role', $EmailRoleName,
        '--query', '[].principalId', '--output', 'tsv'))
    return ($principalIds -contains $PrincipalId)
}

# Returns the API's email settings, built from host names read from Azure (never written in the
# repository); a dry run uses placeholders for what it could not read or only plans to create.
function Get-EmailSettings {
    $hostName = Resolve-ReadValue (Get-CommunicationServiceProperty 'hostName') `
        "the host name of $CommunicationServiceName" $CommunicationHostPlaceholder
    $senderDomain = Resolve-ReadValue (Get-ManagedDomainProperty 'mailFromSenderDomain') `
        "the sender domain of $ManagedDomainName" $SenderDomainPlaceholder
    $webAppHostName = Get-AppHostName $WebAppName $WebAppHostPlaceholder
    return @{
        $EmailEndpointSetting = $EmailEndpointFormat -f $hostName
        $EmailSenderAddressSetting = $EmailSenderAddressFormat -f $senderDomain
        $EmailSignInUrlSetting = $EmailSignInUrlFormat -f $webAppHostName
    }
}

# Creates and wires what the API needs to send email; its settings come from Get-EmailSettings.
function Set-EmailResources {
    Register-CommunicationProvider
    Add-EmailService
    Add-ManagedDomain
    Add-CommunicationService
    Connect-ManagedDomain
    Grant-EmailSenderRole
}

# ---------------------------------------------------------------------------------------------
# Summary
# ---------------------------------------------------------------------------------------------

# Prints what changed (or would change) and the next step, without any secret value.
function Write-Summary {
    Write-Host ''
    $verb = if ($WhatIf) { 'Would change' } else { 'Changed' }
    if ($script:Changes.Count -eq 0) { Write-Host 'Nothing to change: the setup is already complete.' }
    else {
        Write-Host "${verb}:"
        foreach ($change in $script:Changes) { Write-Host "  - $change" }
    }
    Write-PredictedStops
    Write-Host ''
    Write-Host "Next step: as the Entra admin of SQL server $SqlServerName, run $SqlScriptPath"
    Write-Host "on database $DatabaseName (for example in the portal query editor) for the API user;"
    Write-Host 'run it again after #102 for the deploy user. See infra/README.md.'
}

# Prints the steps at which a real run would stop, found by a signed-in dry run.
function Write-PredictedStops {
    if ($script:PredictedStops.Count -eq 0) { return }
    Write-Host ''
    Write-Host 'A real run would stop with an error:' -ForegroundColor Red
    foreach ($stop in $script:PredictedStops) { Write-Host "  - $stop" -ForegroundColor Red }
}

# ---------------------------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------------------------
$subscriptionName = Get-SignedInSubscription
Assert-CommunicationExtension
Confirm-Run $subscriptionName
Enable-ApiManagedIdentity
Set-EmailResources
$emailSettings = Get-EmailSettings
$apiSettingNames = Get-AppSettingNames $ApiAppName
$webAppSettingNames = Get-AppSettingNames $WebAppName
$clientKey = Get-NewClientKey $apiSettingNames $webAppSettingNames
Set-ApiAppSettings $apiSettingNames $clientKey $emailSettings
Set-WebAppAppSettings $clientKey
foreach ($appName in @($ApiAppName, $WebAppName)) {
    Disable-Ftp $appName
    Disable-BasicPublishingCredentials $appName
    Set-HealthCheckPath $appName
}
Add-AzureServicesFirewallRule
Write-Summary
if ($script:PredictedStops.Count -gt 0) { exit $PredictedStopExitCode }
