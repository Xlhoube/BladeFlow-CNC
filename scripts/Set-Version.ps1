param(
    [Parameter(Mandatory = $true)]
    [string]$Version
)

$ErrorActionPreference = 'Stop'

if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid semantic version '$Version'. Expected MAJOR.MINOR.PATCH (e.g. 0.7.2)."
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $scriptDir
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Update-VersionPattern {
    param(
        [string]$RelativePath,
        [string]$Pattern,
        [string]$Replacement
    )

    $fullPath = Join-Path $root $RelativePath
    if (-not (Test-Path $fullPath)) {
        throw "Version target file not found: $fullPath"
    }

    $content = [System.IO.File]::ReadAllText($fullPath, $utf8NoBom)
    $updated = [System.Text.RegularExpressions.Regex]::Replace($content, $Pattern, $Replacement)
    if ($updated -ceq $content -and -not [System.Text.RegularExpressions.Regex]::IsMatch($content, [System.Text.RegularExpressions.Regex]::Escape($Replacement))) {
        throw "Pattern '$Pattern' did not match inside $RelativePath"
    }

    [System.IO.File]::WriteAllText($fullPath, $updated, $utf8NoBom)
}

Update-VersionPattern 'src\BladeFlow.App\BladeFlow.App.csproj' '<Version>[^<]+</Version>' "<Version>$Version</Version>"
Update-VersionPattern 'src\BladeFlow.App\BladeFlow.App.csproj' '<AssemblyVersion>[^<]+</AssemblyVersion>' "<AssemblyVersion>$Version.0</AssemblyVersion>"
Update-VersionPattern 'src\BladeFlow.App\BladeFlow.App.csproj' '<FileVersion>[^<]+</FileVersion>' "<FileVersion>$Version.0</FileVersion>"

Update-VersionPattern 'src\BladeFlow.App\BridgeDispatcher.cs' 'public const string AppVersion = "[^"]+";' "public const string AppVersion = `"$Version`";"
Update-VersionPattern 'frontend\src\App.tsx' "const \[appVersion, setAppVersion\] = useState<string>\('[^']+'\);" "const [appVersion, setAppVersion] = useState<string>('$Version');"
Update-VersionPattern 'frontend\src\bridge\nativeBridge.ts' "appVersion:\s*'[^']+'" "appVersion: '$Version'"
Update-VersionPattern 'installer\BladeFlow.iss' '#define MyAppVersion "[^"]+"' "#define MyAppVersion `"$Version`""
Update-VersionPattern 'installer\Install-BladeFlow.ps1' 'Instalador BladeFlow CNC v\d+\.\d+\.\d+' "Instalador BladeFlow CNC v$Version"
Update-VersionPattern 'package.ps1' "\[string\]\`$Version = '[^']+'" "[string]`$Version = '$Version'"
Update-VersionPattern 'MEMORY.md' '- \*\*Version:\*\* v\d+\.\d+\.\d+' "- **Version:** v$Version"

Write-Host "Updated all 8 versioned files cleanly to v$Version." -ForegroundColor Green
