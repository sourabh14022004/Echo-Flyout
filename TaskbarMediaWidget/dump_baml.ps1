$bytes = [System.IO.File]::ReadAllBytes('bin\Debug\net8.0-windows10.0.19041.0\Wpf.Ui.dll')
$asm = [System.Reflection.Assembly]::Load($bytes)
$stream = $asm.GetManifestResourceStream('Wpf.Ui.g.resources')
$r = New-Object System.Resources.ResourceReader($stream)
$type = $null
$data = $null
$r.GetResourceData('controls/toggleswitch/toggleswitch.baml', [ref]$type, [ref]$data)
$chars = [System.Text.Encoding]::ASCII.GetString($data)
$regex = [regex]'[A-Za-z0-9_]{4,}'
$matches = $regex.Matches($chars) | ForEach-Object { $_.Value } | Select-Object -Unique
$matches | Where-Object { $_ -match 'Brush|Color|Fill|Stroke|Mouse|Hover|Pointer|Knob|Curtain' }
