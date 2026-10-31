Add-Type -AssemblyName PresentationFramework
$bytes = [System.IO.File]::ReadAllBytes('bin\Debug\net8.0-windows10.0.19041.0\Wpf.Ui.dll')
[System.Reflection.Assembly]::Load($bytes) | Out-Null

$dict = New-Object Wpf.Ui.Markup.ThemesDictionary
$dict.Theme = [Wpf.Ui.Appearance.ApplicationTheme]::Dark

$keys = @(
    'ToggleSwitchFillOn',
    'ToggleSwitchFillOnPointerOver',
    'ToggleSwitchFillOnPressed',
    'ToggleSwitchFillOff',
    'ToggleSwitchFillOffPointerOver',
    'ToggleSwitchFillOffPressed',
    'ToggleSwitchKnobFillOn',
    'ToggleSwitchKnobFillOnPointerOver',
    'ToggleSwitchKnobFillOnPressed',
    'ToggleSwitchKnobFillOff',
    'ToggleSwitchKnobFillOffPointerOver',
    'ToggleSwitchKnobFillOffPressed',
    'ToggleSwitchStrokeOn',
    'ToggleSwitchStrokeOnPointerOver',
    'ToggleSwitchStrokeOff',
    'ToggleSwitchStrokeOffPointerOver'
)

foreach ($k in $keys) {
    $val = $dict[$k]
    if ($val -is [System.Windows.Media.SolidColorBrush]) {
        Write-Output "$k = $($val.Color.ToString())"
    } else {
        Write-Output "$k = $val"
    }
}
