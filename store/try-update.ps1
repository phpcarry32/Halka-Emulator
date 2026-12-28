# Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
# SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.
# Replaces the installed Store package while Android runs, and again while only adb is left. Halka must open after both.
Add-Type -Namespace Win -Name Pkg -MemberDefinition @'
[DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern int GetPackageFullName(IntPtr process, ref int length, System.Text.StringBuilder name);
'@
function Show-Parts {
  foreach ($p in Get-Process adb, qemu-system-*, emulator, halka, HalkaEmulator, netsimd -ErrorAction Ignore) {
    $n = 300; $b = [System.Text.StringBuilder]::new(300)
    $r = [Win.Pkg]::GetPackageFullName($p.Handle, [ref]$n, $b)
    "  $($p.Name) $($p.Id): " + $(if ($r) { 'outside the package' } else { "inside $b" })
  }
}
$bad = 0
function Update-Halka($file, $when) {
  "== $when"; Show-Parts
  try { Add-AppxPackage $file -ErrorAction Stop; 'Updated without closing anything' }
  catch {
    "In use: $($_.Exception.Message.Split("`n")[0])"
    try { Add-AppxPackage $file -ForceApplicationShutdown -ErrorAction Stop; 'Updated after Windows closed the package' }
    catch { "FAIL update: $($_.Exception.Message)"; $script:bad++ }
  }
  "Now $((Get-AppxPackage *Halka*).Version)"; Show-Parts
  $v = $null; try { $v = halka version 2>&1 } catch { $v = $_ }
  if ("$v" -match '^halka \d') { "PASS the command works: $v" } else { "FAIL the command: $v"; $script:bad++ }
  Start-Process "shell:AppsFolder\$((Get-AppxPackage *Halka*).PackageFamilyName)!Halka" -ErrorAction Continue
  Start-Sleep 12
  $w = @(Get-Process HalkaEmulator -ErrorAction Ignore)
  if ($w.Count -eq 1) { "PASS the window opens: $($w[0].Path)" } else { "FAIL the window does not open"; $script:bad++ }
  halka devices
}
Update-Halka next1.msix 'Android runs, no window'
Get-Process HalkaEmulator -ErrorAction Ignore | Stop-Process; Start-Sleep 3
halka stop --all
Update-Halka next2.msix 'only adb is left'
Get-WinEvent -LogName 'Microsoft-Windows-AppModel-Runtime/Admin' -MaxEvents 40 -ErrorAction Ignore | Where-Object LevelDisplayName -in 'Error', 'Warning' | ForEach-Object { "  $($_.Id) $($_.Message.Split("`n")[0])" }
"Failed checks: $bad"
exit $bad
