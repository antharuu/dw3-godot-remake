$ErrorActionPreference = 'Stop'
function Trace-Step([string]$step) {
    if ($env:DW3_LAUNCHER_TRACE) { [Console]::Error.WriteLine("DIAG ps pid=$PID step=$step time=$([DateTime]::UtcNow.ToString('O'))") }
}
Trace-Step 'script-start'
$root = $env:DW3_LAUNCHER_ROOT
$dotnet = $env:DW3_LAUNCHER_DOTNET
Trace-Step 'before-sdk-path'
$sdkRoot = [System.IO.Path]::GetFullPath($env:DW3_DOTNET_SDK_ROOT)
Trace-Step 'after-sdk-path'
if (-not [System.IO.Directory]::Exists($sdkRoot)) {
    [Console]::Error.WriteLine("SDK_ROOT_REQUIRED: SDK directory does not exist: $sdkRoot")
    exit 2
}
Trace-Step 'before-temp-path'
$tempRoot = [System.IO.Path]::GetTempPath()
Trace-Step 'after-temp-path'
$temp = Join-Path $tempRoot ('dw3-sdk-' + [guid]::NewGuid().ToString('N'))
Trace-Step 'after-join-temp'
$code = 2
try {
    [void][System.IO.Directory]::CreateDirectory($temp)
    Trace-Step 'before-read-config'
    $settings = Get-Content -LiteralPath (Join-Path $root 'global.json') -Raw | ConvertFrom-Json
    Trace-Step 'after-read-config'
    $settings.sdk | Add-Member -NotePropertyName paths -NotePropertyValue @($sdkRoot, '$host$') -Force
    $json = $settings | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText((Join-Path $temp 'global.json'), $json, [System.Text.UTF8Encoding]::new($false))
    Trace-Step 'before-push-location'
    Push-Location -LiteralPath $temp
    Trace-Step 'before-game-build'
    try {
        & $dotnet build (Join-Path $root 'src\Dw3.Game\Dw3.Game.csproj') --nologo
        Trace-Step 'after-game-build'
        $code = $LASTEXITCODE
        if ($code -eq 0) {
            Trace-Step 'before-extractor-build'
            & $dotnet build (Join-Path $root 'src\Dw3.Extractor\Dw3.Extractor.csproj') --nologo
            Trace-Step 'after-extractor-build'
            $code = $LASTEXITCODE
        }
    }
    finally {
        Pop-Location
    }
}
finally {
    if ([System.IO.Directory]::Exists($temp)) {
        try {
            Trace-Step 'before-cleanup'
            Remove-Item -LiteralPath $temp -Recurse -Force
            Trace-Step 'after-cleanup'
        }
        catch {
            [Console]::Error.WriteLine("SDK_CLEANUP_FAILED: $temp : $($_.Exception.Message)")
            if ($code -eq 0) {
                $code = 2
            }
        }
    }
}
exit $code
