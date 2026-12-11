param([string]$OutDir = "captures")
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class Cap {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
}
"@

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$proc = Get-Process CloudModzOptimizer | Select-Object -First 1

function Save-Window([string]$name) {
  $proc.Refresh()
  $h = $proc.MainWindowHandle
  if ($h -eq [IntPtr]::Zero) { Write-Output "$name : no window"; return }
  $r = New-Object Cap+RECT
  [Cap]::GetWindowRect($h, [ref]$r) | Out-Null
  $w = $r.Right - $r.Left
  $ht = $r.Bottom - $r.Top
  $bmp = New-Object System.Drawing.Bitmap $w, $ht
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  [Cap]::PrintWindow($h, $hdc, 2) | Out-Null
  $g.ReleaseHdc($hdc)
  $g.Dispose()
  $bmp.Save((Join-Path $OutDir ($name + ".png")), [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Output ($name + " saved")
}

$pidCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$win = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children, $pidCond)
if (-not $win) { Write-Output "no automation window"; exit 1 }

function Select-Nav([string]$label) {
  $nameCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $label)
  $el = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $nameCond)
  if (-not $el) { Write-Output ("missing: " + $label); return }
  $pattern = $null
  if ($el.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) {
    $pattern.Select()
    Write-Output ("selected: " + $label)
  } elseif ($el.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) {
    $pattern.Toggle()
    Write-Output ("toggled: " + $label)
  } else { Write-Output ("no pattern: " + $label) }
}

Save-Window "01-dashboard"
Select-Nav "Optimizar"
Start-Sleep -Seconds 4
Save-Window "02-optimizar"
Select-Nav "Hardware"
Start-Sleep -Seconds 4
Save-Window "03-hardware"
Select-Nav "Limpieza"
Start-Sleep -Seconds 2
Save-Window "04-limpieza"
Select-Nav "Ajustes"
Start-Sleep -Seconds 2
Save-Window "05-ajustes"