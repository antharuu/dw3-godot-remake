$ErrorActionPreference = 'Stop'
$root = $env:DW3_LAUNCHER_ROOT
$dotnet = $env:DW3_LAUNCHER_DOTNET
$sdkRoot = [System.IO.Path]::GetFullPath($env:DW3_DOTNET_SDK_ROOT)
if (-not [System.IO.Directory]::Exists($sdkRoot)) {
    [Console]::Error.WriteLine("SDK_ROOT_REQUIRED: SDK directory does not exist: $sdkRoot")
    exit 2
}
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('dw3-sdk-' + [guid]::NewGuid().ToString('N'))
$code = 2
try {
    [void][System.IO.Directory]::CreateDirectory($temp)
    $settings = Get-Content -LiteralPath (Join-Path $root 'global.json') -Raw | ConvertFrom-Json
    $settings.sdk | Add-Member -NotePropertyName paths -NotePropertyValue @($sdkRoot, '$host$') -Force
    $json = $settings | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText((Join-Path $temp 'global.json'), $json, [System.Text.UTF8Encoding]::new($false))
    Push-Location -LiteralPath $temp
    try {
        & $dotnet build (Join-Path $root 'src\Dw3.Game\Dw3.Game.csproj') --nologo
        $code = $LASTEXITCODE
        if ($code -eq 0) {
            & $dotnet build (Join-Path $root 'src\Dw3.Extractor\Dw3.Extractor.csproj') --nologo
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
            Remove-Item -LiteralPath $temp -Recurse -Force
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
