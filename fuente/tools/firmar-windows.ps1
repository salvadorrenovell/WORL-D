#requires -Version 5.1
param(
    [Parameter(Mandatory = $true)][string]$Entrada,
    [Parameter(Mandatory = $true)][string]$Salida,
    [Parameter(Mandatory = $true)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$HuellaCertificado,
    [Parameter(Mandatory = $true)][uri]$ServidorTiempo,
    [string]$SignTool = 'signtool.exe'
)

$ErrorActionPreference = 'Stop'
if ($ServidorTiempo.Scheme -notin @('http','https') -or -not $ServidorTiempo.IsAbsoluteUri) {
    throw 'Indica la URL RFC 3161 del proveedor de la firma.'
}
$origen = (Resolve-Path -LiteralPath $Entrada).ProviderPath
$destino = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Salida)
if ((Test-Path -LiteralPath $destino) -or [IO.Path]::GetExtension($destino) -ne '.exe') {
    throw 'La salida debe ser un nuevo archivo .exe.'
}
$tool = (Get-Command $SignTool -CommandType Application).Source
$certificado = Get-Item -LiteralPath ("Cert:\CurrentUser\My\" + $HuellaCertificado)
if (-not $certificado.HasPrivateKey) {
    throw 'El certificado seleccionado no tiene acceso a la clave de firma.'
}
if ($certificado.NotBefore -gt (Get-Date) -or $certificado.NotAfter -le (Get-Date)) {
    throw 'El certificado de firma está fuera de su período de validez.'
}

$carpeta = [IO.Path]::GetDirectoryName($destino)
$temporal = [IO.Path]::Combine($carpeta, '.world-sign-' + [guid]::NewGuid().ToString('N') + '.exe')
try {
    Copy-Item -LiteralPath $origen -Destination $temporal
    & $tool sign /sha1 $HuellaCertificado /fd SHA256 /tr $ServidorTiempo.AbsoluteUri /td SHA256 $temporal
    if ($LASTEXITCODE -ne 0) { throw "La firma no terminó correctamente ($LASTEXITCODE)." }
    & $tool verify /pa /all /tw /v $temporal
    if ($LASTEXITCODE -ne 0) { throw "La firma o el sello no pasaron la verificación ($LASTEXITCODE)." }
    $firma = Get-AuthenticodeSignature -LiteralPath $temporal
    if ($firma.Status -ne 'Valid' -or $null -eq $firma.SignerCertificate -or
        $firma.SignerCertificate.Thumbprint -ne $HuellaCertificado) {
        throw 'El firmante o la validez de la firma no coincide con lo solicitado.'
    }
    if ($null -eq $firma.TimeStamperCertificate) {
        throw 'No se pudo validar el sello de tiempo.'
    }
    [IO.File]::Move($temporal, $destino)
    Get-FileHash -LiteralPath $destino -Algorithm SHA256
}
finally {
    if (Test-Path -LiteralPath $temporal) { Remove-Item -LiteralPath $temporal }
}
