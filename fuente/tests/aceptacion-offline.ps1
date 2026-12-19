param(
    [Parameter(Mandatory=$true)][string]$Installer,
    [Parameter(Mandatory=$true)][string]$ManagedSha256,
    [Parameter(Mandatory=$true)][string]$ExistingProject,
    [Parameter(Mandatory=$true)][string]$Evidence
)

$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT' -or -not [Environment]::Is64BitOperatingSystem) {
    throw 'La aceptación del instalador requiere una sesión de Windows x64.'
}
$installerPath = (Resolve-Path -LiteralPath $Installer).Path
$projectPath = (Resolve-Path -LiteralPath $ExistingProject).Path
if ($ManagedSha256 -notmatch '^[a-fA-F0-9]{64}$' -or [IO.Path]::GetExtension($projectPath) -ine '.world') {
    throw 'Indica la huella SHA-256 del binario administrado y un proyecto WORLD existente.'
}
$installed = Join-Path $env:LOCALAPPDATA 'Programs\WORL-D\WORL-D.exe'
$registration = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WORL-D-Nativo'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'WORL-D.lnk'
if ((Test-Path -LiteralPath $installed) -or (Test-Path -LiteralPath $registration) -or (Test-Path -LiteralPath $shortcut)) {
    throw 'Utiliza una cuenta de prueba limpia para este ensayo de primera instalación.'
}
if (@(Get-NetAdapter -IncludeHidden | Where-Object { $_.Status -eq 'Up' -and $_.InterfaceDescription -notmatch 'Loopback' }).Count -gt 0) {
    throw 'La VM debe tener todos los adaptadores de red desconectados durante el ensayo.'
}
$x86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
$sdkPaths = @(
    "$env:ProgramFiles\dotnet\sdk",
    "$x86\dotnet\sdk",
    "$x86\Windows Kits\10\bin",
    "$env:LOCALAPPDATA\Microsoft\dotnet\sdk",
    "$env:USERPROFILE\.dotnet\sdk"
)
if ($env:DOTNET_ROOT) { $sdkPaths += (Join-Path $env:DOTNET_ROOT 'sdk') }
if (@($sdkPaths | Where-Object { Test-Path -LiteralPath $_ }).Count -gt 0 -or (Get-Command msbuild.exe -ErrorAction SilentlyContinue)) {
    throw 'La VM de prueba contiene herramientas de desarrollo.'
}
if ((Get-Command dotnet.exe -ErrorAction SilentlyContinue) -and @(& dotnet.exe --list-sdks).Count -gt 0) {
    throw 'La VM de prueba tiene un SDK de .NET en el PATH.'
}

New-Item -ItemType Directory -Path $Evidence -Force | Out-Null
$out = (Resolve-Path -LiteralPath $Evidence).Path
$projectCopy = Join-Path $out 'Proyecto existente QA.world'
if (Test-Path -LiteralPath $projectCopy) { throw 'Usa una carpeta de evidencia nueva para la copia de prueba.' }
Copy-Item -LiteralPath $projectPath -Destination $projectCopy
$installerHash = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash
$projectHash = (Get-FileHash -LiteralPath $projectPath -Algorithm SHA256).Hash
$record = [ordered]@{
    fecha_utc = [DateTime]::UtcNow.ToString('o')
    sistema = Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, BuildNumber
    sha256_instalador = $installerHash
    sha256_binario_esperado = $ManagedSha256
    sha256_proyecto_original = $projectHash
    red = 'Sin adaptadores activos al comienzo del ensayo'
    sdk = 'Sin SDK de desarrollo en las ubicaciones comprobadas'
    resultado = 'PENDIENTE'
}
try {
    Write-Host 'Confirma la instalación y elige No cuando se ofrezca abrir el programa.'
    $setup = Start-Process -FilePath $installerPath -PassThru
    if (-not $setup.WaitForExit(300000)) { throw 'No terminó la instalación en cinco minutos.' }
    if ($setup.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $installed)) {
        throw "Instalación fallida o cancelada. Código del instalador $($setup.ExitCode)."
    }
    $record.sha256_binario_instalado = (Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash
    if ($record.sha256_binario_instalado -ine $ManagedSha256) { throw 'El binario instalado no coincide con la candidata.' }

    $openingLog = Join-Path $out 'apertura.txt'
    $open = Start-Process -FilePath $installed -ArgumentList ('--verify-open "{0}" "{1}"' -f $projectCopy,$openingLog) -PassThru
    if (-not $open.WaitForExit(60000)) { throw 'La apertura del proyecto no terminó en un minuto.' }
    if ($open.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $openingLog)) { throw 'Falló la apertura del proyecto existente.' }

    foreach ($area in @('series','workshop')) {
        $log = Join-Path $out ($area + '.txt')
        $test = Start-Process -FilePath $installed -ArgumentList ('--verify-{0} "{1}"' -f $area,$log) -PassThru
        if (-not $test.WaitForExit(180000) -or $test.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $log)) {
            throw "Falló la prueba de $area."
        }
    }

    $selfTestLog = Join-Path $out 'regresiones.txt'
    $tests = Start-Process -FilePath $installed -ArgumentList ('--verify "{0}"' -f $selfTestLog) -PassThru
    if (-not $tests.WaitForExit(300000)) { throw 'El ejecutable instalado no terminó las regresiones.' }
    if ($tests.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $selfTestLog)) { throw 'Falló la suite del ejecutable instalado.' }
    if ((Get-FileHash -LiteralPath $projectCopy -Algorithm SHA256).Hash -ine $projectHash -or
        (Get-FileHash -LiteralPath $projectPath -Algorithm SHA256).Hash -ine $projectHash) {
        throw 'El proyecto existente o su copia cambiaron durante el ensayo.'
    }
    if (-not (Test-Path -LiteralPath $shortcut) -or -not (Test-Path -LiteralPath $registration)) {
        throw 'Faltan el acceso directo o el registro de instalación.'
    }
    if (@(Get-NetAdapter -IncludeHidden | Where-Object { $_.Status -eq 'Up' -and $_.InterfaceDescription -notmatch 'Loopback' }).Count -gt 0) {
        throw 'La VM volvió a tener un adaptador activo durante el ensayo.'
    }
    $record.resultado = 'OK'
} catch {
    $record.resultado = 'FALLO'
    $record.error = $_.Exception.Message
    throw
} finally {
    $record | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $out 'instalacion-offline.json') -Encoding UTF8
}
