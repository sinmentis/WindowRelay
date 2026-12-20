<#
  Merges the per-culture packages built by WindowRelay.Msi.wixproj into one multilingual MSI.
  The first culture is the base package; every other culture becomes an embedded language transform named by
  its LCID. Windows Installer applies the transform that matches the user's display language automatically;
  "msiexec /i WindowRelay.msi TRANSFORMS=:2052" picks one explicitly.
#>
param(
    [Parameter(Mandatory)][string]$BuildDir,
    [Parameter(Mandatory)][string]$Cultures,
    [Parameter(Mandatory)][string]$Output,
    [string]$Name = 'WindowRelay.msi'
)

$ErrorActionPreference = 'Stop'
$installer = New-Object -ComObject WindowsInstaller.Installer
# Language transforms switch the database codepage (msiTransformErrorChangeCodePage); allow only that.
$ChangeCodepage = 0x20

function Unwrap([object[]]$arguments) {
    if ($null -eq $arguments) { return $null }
    , @($arguments | ForEach-Object { if ($_ -is [psobject]) { $_.psobject.BaseObject } else { $_ } })
}
function Call($target, [string]$method, [object[]]$arguments) {
    $target.GetType().InvokeMember($method, 'InvokeMethod', $null, $target, (Unwrap $arguments))
}
function Get($target, [string]$property, [object[]]$arguments) {
    $target.GetType().InvokeMember($property, 'GetProperty', $null, $target, (Unwrap $arguments))
}
function Set-ComProperty($target, [string]$property, [object[]]$arguments) {
    [void]$target.GetType().InvokeMember($property, 'SetProperty', $null, $target, (Unwrap $arguments))
}
function Open-Database([string]$path, [int]$mode) { Call $installer 'OpenDatabase' @($path, $mode) }
function Get-MsiProperty($database, [string]$name) {
    $view = Call $database 'OpenView' @("SELECT ``Value`` FROM ``Property`` WHERE ``Property`` = '$name'")
    [void](Call $view 'Execute' $null)
    $record = Call $view 'Fetch' $null
    $value = Get $record 'StringData' @(1)
    [void](Call $view 'Close' $null)
    $value
}
function Close-Com { foreach ($o in $args) { if ($o) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($o) } } [GC]::Collect(); [GC]::WaitForPendingFinalizers() }

$cultureList = $Cultures -split ';' | Where-Object { $_ }
$work = Join-Path ([IO.Path]::GetTempPath()) ("WindowRelay-msi-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
    $basePath = Join-Path $work 'base.msi'
    Copy-Item (Join-Path $BuildDir "$($cultureList[0])\$Name") $basePath
    $base = Open-Database $basePath 0
    $productCode = Get-MsiProperty $base 'ProductCode'
    $baseLanguage = Get-MsiProperty $base 'ProductLanguage'

    $transforms = [ordered]@{}
    foreach ($culture in $cultureList | Select-Object -Skip 1) {
        $copy = Join-Path $work "$culture.msi"
        Copy-Item (Join-Path $BuildDir "$culture\$Name") $copy
        # A language transform must not change the product identity.
        $db = Open-Database $copy 1
        $view = Call $db 'OpenView' @("UPDATE ``Property`` SET ``Value`` = '$productCode' WHERE ``Property`` = 'ProductCode'")
        [void](Call $view 'Execute' $null); [void](Call $view 'Close' $null)
        [void](Call $db 'Commit' $null)
        $language = Get-MsiProperty $db 'ProductLanguage'
        $mst = Join-Path $work "$language.mst"
        [void](Call $db 'GenerateTransform' @($base, $mst))
        [void](Call $db 'CreateTransformSummaryInfo' @($base, $mst, $ChangeCodepage, 0))
        Close-Com $view $db
        $transforms[$language] = $mst
    }
    Close-Com $base

    $merged = Open-Database $basePath 1
    $storages = Call $merged 'OpenView' @('SELECT `Name`, `Data` FROM `_Storages`')
    [void](Call $storages 'Execute' $null)
    foreach ($language in $transforms.Keys) {
        $record = Call $installer 'CreateRecord' @(2)
        Set-ComProperty $record 'StringData' @(1, $language)
        [void](Call $record 'SetStream' @(2, $transforms[$language]))
        [void](Call $storages 'Modify' @(3, $record))
        Close-Com $record
    }
    [void](Call $storages 'Close' $null)
    $summary = Get $merged 'SummaryInformation' @(20)
    $platform = (Get $summary 'Property' @(7)).Split(';')[0]
    $template = "$platform;" + ((@($baseLanguage) + $transforms.Keys) -join ',')
    Set-ComProperty $summary 'Property' @(7, $template)
    [void](Call $summary 'Persist' $null)
    [void](Call $merged 'Commit' $null)
    Close-Com $summary $storages $merged

    # Every transform must apply cleanly and switch the package language.
    $db = Open-Database $basePath 0
    $written = Get (Get $db 'SummaryInformation' @(0)) 'Property' @(7)
    if ($written -ne $template) { throw "Template is '$written', expected '$template'." }
    Close-Com $db
    foreach ($language in $transforms.Keys) {
        $check = Join-Path $work "check-$language.msi"
        Copy-Item $basePath $check
        $db = Open-Database $check 1
        [void](Call $db 'ApplyTransform' @($transforms[$language], $ChangeCodepage))
        if ((Get-MsiProperty $db 'ProductLanguage') -ne $language) { throw "Transform $language did not apply." }
        Close-Com $db
    }

    Copy-Item $basePath $Output -Force
    Write-Host "Multilingual MSI: $Output ($baseLanguage + $($transforms.Keys -join ', '))"
}
finally {
    Close-Com $installer
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
