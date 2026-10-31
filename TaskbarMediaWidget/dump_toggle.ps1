$bytes = [System.IO.File]::ReadAllBytes('bin\Debug\net8.0-windows10.0.19041.0\Wpf.Ui.dll')
$asm = [System.Reflection.Assembly]::Load($bytes)
$stream = $asm.GetManifestResourceStream('Wpf.Ui.g.resources')
$r = New-Object System.Resources.ResourceReader($stream)
foreach ($entry in $r) {
    if ($entry.Key -like '*toggle*') {
        Write-Output $entry.Key
    }
}
