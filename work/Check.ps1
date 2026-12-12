$ErrorActionPreference = 'Stop'
$file = (Resolve-Path work\previous-releases\PC-Monitor-Compact-v1.2.exe).Path
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
$form = [Activator]::CreateInstance($assembly.GetType('MonitorWindow', $true), $true)
try {
    $menu = $form.ContextMenuStrip
    $item = $menu.Items[$menu.Items.Count - 2]
    if ($item.Text -ne 'Автозагрузка') { throw 'Startup item missing' }
    if ($form.ClientSize.Width -ne 65 -or $form.ClientSize.Height -ne 75 -or $form.Controls.Count -ne 8) { throw 'Overlay layout changed' }
    $refresh = $assembly.GetType('StartupMenu', $true).GetMethod('Refresh', [Reflection.BindingFlags]'Static,NonPublic')
    $refresh.Invoke($null, @($menu, (New-Object ComponentModel.CancelEventArgs)))
    $assembly.GetName().Version.ToString()
    $menu.Items | ForEach-Object Text
    'Passed layout and menu opening checks'
}
finally { $form.Close(); $form.Dispose() }
