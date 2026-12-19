# 把 app.ico 写入 exe 的 PE 图标资源（.NET apphost 不会自动带 ApplicationIcon）
param([string]$Exe = 'F:\PasswordVault\PasswordVault.exe', [string]$Ico = 'F:\playground\valut\src\PasswordVault.Desktop\Assets\app.ico')
$bytes = [System.IO.File]::ReadAllBytes($Ico)
$count = [BitConverter]::ToUInt16($bytes, 4)
# RT_ICON 数据（每项就是一个 DIB）
$icons = @()
for ($i = 0; $i -lt $count; $i++) {
    $size = [BitConverter]::ToUInt32($bytes, 6 + 16 * $i + 8)
    $off = [BitConverter]::ToUInt32($bytes, 6 + 16 * $i + 12)
    $copy = New-Object byte[] $size
    [Array]::Copy($bytes, $off, $copy, 0, $size)
    $icons += , [PSCustomObject]@{
        Id   = $i + 1
        Data = $copy
    }
}
# RT_GROUP_ICON：ico 头 + 条目（偏移字段换成资源 ID）
$grp = [byte[]](0, 0, 1, 0) + [BitConverter]::GetBytes([uint16]$count)
for ($i = 0; $i -lt $count; $i++) {
    $src = 6 + 16 * $i
    $grp += $bytes[$src..($src + 11)]           # w,h,nc,cr,planes,bitcount,bytesInRes
    $grp += [BitConverter]::GetBytes([uint16]($i + 1))  # 资源 ID 取代偏移
}
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PeIcon {
    [DllImport("kernel32", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr BeginUpdateResource(string p, bool bDeleteExistingResources);
    [DllImport("kernel32", SetLastError=true)] public static extern bool UpdateResource(IntPtr h, IntPtr type, IntPtr name, int lang, byte[] data, int size);
    [DllImport("kernel32", SetLastError=true)] public static extern bool EndUpdateResource(IntPtr h, bool discard);
    public static IntPtr RT_ICON = (IntPtr)3;
    public static IntPtr RT_GROUP_ICON = (IntPtr)14;
}
'@
# 先整体删除旧图标资源再写入（bDeleteExistingResources 会删所有资源，不行；逐个删）
$h = [PeIcon]::BeginUpdateResource($Exe, $false)
if ($h -eq [IntPtr]::Zero) { throw "BeginUpdateResource 失败 err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error()) exe=$Exe" }
foreach ($ic in $icons) {
    if (-not [PeIcon]::UpdateResource($h, [PeIcon]::RT_ICON, [IntPtr]$ic.Id, 1033, $ic.Data, $ic.Data.Length)) {
        throw "UpdateResource RT_ICON $($ic.Id) 失败 err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
    }
}
if (-not [PeIcon]::UpdateResource($h, [PeIcon]::RT_GROUP_ICON, [IntPtr]1, 1033, $grp, $grp.Length)) {
    throw "UpdateResource RT_GROUP_ICON 失败 err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
}
if (-not [PeIcon]::EndUpdateResource($h, $false)) {
    throw "EndUpdateResource 失败 err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
}
"icon patched into $Exe"
