param(
  [string]$Exe = "F:\从0开始的AI制作曹操传MOD\曹操传加强版6.5（未加密）\基底\加强版6.5未加密版\加强版6.5未加密版\Ekd5.exe",
  [string]$OutJson = "F:\从0开始的AI制作曹操传MOD\曹操传加强版6.5（未加密）\data管理器\config\ui-engine\dialog-templates-ccz-6.5.json"
)

$ErrorActionPreference = "Stop"
$b = [System.IO.File]::ReadAllBytes($Exe)
$pe = [BitConverter]::ToInt32($b, 0x3C)
$opt = $pe + 24
$optSize = [BitConverter]::ToUInt16($b, $pe + 20)
$secOff = $opt + $optSize
$secCount = [BitConverter]::ToUInt16($b, $pe + 6)
$secs = @()
for ($i = 0; $i -lt $secCount; $i++) {
  $o = $secOff + $i * 40
  $secs += [pscustomobject]@{
    Name     = [System.Text.Encoding]::ASCII.GetString($b, $o, 8).TrimEnd([char]0)
    VA       = [BitConverter]::ToUInt32($b, $o + 12)
    VSize    = [BitConverter]::ToUInt32($b, $o + 8)
    Raw      = [BitConverter]::ToUInt32($b, $o + 20)
    RawSize  = [BitConverter]::ToUInt32($b, $o + 16)
  }
}

function R2O([uint32]$rva) {
  foreach ($s in $secs) {
    if ($rva -ge $s.VA -and $rva -lt ($s.VA + $s.VSize)) { return [int]($s.Raw + ($rva - $s.VA)) }
  }
  return -1
}

# ---- 资源目录：找出全部 RT_DIALOG(5) ----
$resRva = [BitConverter]::ToUInt32($b, $opt + 112)
$base = R2O $resRva
$dialogs = New-Object System.Collections.ArrayList

function Walk-Res([int]$dirOff, [string]$prefix) {
  $named = [BitConverter]::ToUInt16($b, $dirOff + 12)
  $ids = [BitConverter]::ToUInt16($b, $dirOff + 14)
  for ($i = 0; $i -lt ($named + $ids); $i++) {
    $e = $dirOff + 16 + $i * 8
    $nameField = [BitConverter]::ToUInt32($b, $e)
    $dataField = [BitConverter]::ToUInt32($b, $e + 4)
    $isName = ($nameField -band 0x80000000) -ne 0
    $isDir = ($dataField -band 0x80000000) -ne 0
    if ($isName) {
      $no = $base + [int]($nameField -band 0x7FFFFFFF)
      $len = [BitConverter]::ToUInt16($b, $no)
      $id = "N:" + [System.Text.Encoding]::Unicode.GetString($b, $no + 2, $len * 2)
    }
    else { $id = "$nameField" }
    $newPrefix = if ($prefix -eq "") { $id } else { "$prefix/$id" }
    if ($isDir) { Walk-Res ($base + ($dataField -band 0x7FFFFFFF)) $newPrefix }
    else {
      $de = $base + [int]$dataField
      $dataRva = [BitConverter]::ToUInt32($b, $de)
      $size = [BitConverter]::ToUInt32($b, $de + 4)
      if ($prefix -like "5/*" -or $prefix -eq "5") {
        $parts = $newPrefix.Split('/')
        $nameId = if ($parts.Count -ge 2) { $parts[1] } else { $id }
        [void]$dialogs.Add([pscustomobject]@{ Id = $nameId; Lang = $id; Rva = $dataRva; Size = $size; Offset = (R2O $dataRva) })
      }
    }
  }
}
Walk-Res $base ""

# ---- 模板解析 ----
function Read-SzOrOrd([int]$p, [ref]$next) {
  $w = [BitConverter]::ToUInt16($b, $p)
  if ($w -eq 0x0000) { $next.Value = $p + 2; return $null }
  if ($w -eq 0xFFFF) { $next.Value = $p + 4; return "ord$([BitConverter]::ToUInt16($b, $p + 2))" }
  $end = $p
  while ($true) {
    $c = [BitConverter]::ToUInt16($b, $end)
    if ($c -eq 0) { break }
    $end += 2
  }
  $next.Value = $end + 2
  return [System.Text.Encoding]::Unicode.GetString($b, $p, $end - $p)
}

$classNames = @{ 0x0080 = "Button"; 0x0081 = "Edit"; 0x0082 = "Static"; 0x0083 = "ListBox"; 0x0084 = "ScrollBar"; 0x0085 = "ComboBox" }

function Decode-Style([uint32]$s) {
  $flags = @()
  if ($s -band 0x80000000) { $flags += "WS_POPUP" }
  if ($s -band 0x40000000) { $flags += "WS_CHILD" }
  if ($s -band 0x10000000) { $flags += "WS_VISIBLE" }
  if ($s -band 0x00C00000) { $flags += "WS_CAPTION" }
  if ($s -band 0x00080000) { $flags += "WS_SYSMENU" }
  if ($s -band 0x00040000) { $flags += "WS_THICKFRAME" }
  if ($s -band 0x00020000) { $flags += "WS_MINIMIZEBOX" }
  if ($s -band 0x00010000) { $flags += "WS_MAXIMIZEBOX" }
  if ($s -band 0x00008000) { $flags += "WS_VSCROLL" }
  if ($s -band 0x00001000) { $flags += "DS_CENTERMOUSE" }
  if ($s -band 0x00000800) { $flags += "DS_CENTER" }
  if ($s -band 0x00000400) { $flags += "DS_CONTROL" }
  if ($s -band 0x00000200) { $flags += "DS_SETFOREGROUND" }
  if ($s -band 0x00000100) { $flags += "DS_NOIDLEMSG" }
  if ($s -band 0x00000080) { $flags += "DS_MODALFRAME" }
  if ($s -band 0x00000040) { $flags += "DS_SETFONT" }
  if ($s -band 0x00000020) { $flags += "DS_LOCALEDIT" }
  if ($s -band 0x00000010) { $flags += "DS_NOFAILCREATE" }
  if ($s -band 0x00000008) { $flags += "DS_FIXEDSYS" }
  if ($s -band 0x00000004) { $flags += "DS_3DLOOK" }
  if ($s -band 0x00000002) { $flags += "DS_SYSMODAL" }
  if ($s -band 0x00000001) { $flags += "DS_ABSALIGN" }
  return ($flags -join "|")
}

$results = New-Object System.Collections.ArrayList
foreach ($d in ($dialogs | Sort-Object { if ($_.Id -like "N:*") { 99999 } else { [int]$_.Id } })) {
  $p = $d.Offset
  $ver = [BitConverter]::ToUInt16($b, $p)
  $sig = [BitConverter]::ToUInt16($b, $p + 2)
  $isEx = ($ver -eq 1 -and $sig -eq 0xFFFF)
  $rec = [ordered]@{ id = $d.Id; rva = ("0x{0:X}" -f $d.Rva); size = $d.Size; extended = $isEx }

  if ($isEx) {
    $helpId = [BitConverter]::ToUInt32($b, $p + 4)
    $exStyle = [BitConverter]::ToUInt32($b, $p + 8)
    $style = [BitConverter]::ToUInt32($b, $p + 12)
    $cItems = [BitConverter]::ToUInt16($b, $p + 16)
    $x = [BitConverter]::ToUInt16($b, $p + 18)
    $y = [BitConverter]::ToUInt16($b, $p + 20)
    $cx = [BitConverter]::ToUInt16($b, $p + 22)
    $cy = [BitConverter]::ToUInt16($b, $p + 24)
    $q = $p + 26
  }
  else {
    $style = [BitConverter]::ToUInt32($b, $p)
    $exStyle = [BitConverter]::ToUInt32($b, $p + 4)
    $cItems = [BitConverter]::ToUInt16($b, $p + 8)
    $x = [BitConverter]::ToUInt16($b, $p + 10)
    $y = [BitConverter]::ToUInt16($b, $p + 12)
    $cx = [BitConverter]::ToUInt16($b, $p + 14)
    $cy = [BitConverter]::ToUInt16($b, $p + 16)
    $q = $p + 18
  }

  $rec.style = ("0x{0:X8}" -f $style)
  $rec.styleFlags = (Decode-Style $style)
  $rec.exStyle = ("0x{0:X8}" -f $exStyle)
  $rec.dsCenter = [bool]($style -band 0x800)
  $rec.dsSetFont = [bool]($style -band 0x40)
  $rec.items = $cItems
  $rec.x = $x; $rec.y = $y; $rec.cx = $cx; $rec.cy = $cy

  $nx = 0
  $rec.menu = Read-SzOrOrd $q ([ref]$nx); $q = $nx
  $rec.class = Read-SzOrOrd $q ([ref]$nx); $q = $nx
  $rec.title = Read-SzOrOrd $q ([ref]$nx); $q = $nx

  if ($style -band 0x40) {
    $rec.fontPoint = [BitConverter]::ToUInt16($b, $q)
    $rec.fontWeight = [BitConverter]::ToUInt16($b, $q + 2)
    $rec.fontItalic = $b[$q + 4]
    $rec.fontCharset = $b[$q + 5]
    $q += 6
    $rec.fontFace = Read-SzOrOrd $q ([ref]$nx); $q = $nx
  }

  $controls = New-Object System.Collections.ArrayList
  for ($i = 0; $i -lt $cItems; $i++) {
    if ($q + 4 -gt $d.Offset + $d.Size) { break }
    # 资源编译器把每个控件项对齐到 DWORD 边界
    $q = [int]([Math]::Ceiling($q / 4.0) * 4)
    if ($q + 4 -gt $d.Offset + $d.Size) { break }
    if ($isEx) {
      $cHelp = [BitConverter]::ToUInt32($b, $q)
      $cEx = [BitConverter]::ToUInt32($b, $q + 4)
      $cStyle = [BitConverter]::ToUInt32($b, $q + 8)
      $cX = [BitConverter]::ToUInt16($b, $q + 12)
      $cY = [BitConverter]::ToUInt16($b, $q + 14)
      $cCx = [BitConverter]::ToUInt16($b, $q + 16)
      $cCy = [BitConverter]::ToUInt16($b, $q + 18)
      $cId = [BitConverter]::ToUInt32($b, $q + 20)
      $q += 24
    }
    else {
      $cStyle = [BitConverter]::ToUInt32($b, $q)
      $cEx = [BitConverter]::ToUInt32($b, $q + 4)
      $cX = [BitConverter]::ToUInt16($b, $q + 8)
      $cY = [BitConverter]::ToUInt16($b, $q + 10)
      $cCx = [BitConverter]::ToUInt16($b, $q + 12)
      $cCy = [BitConverter]::ToUInt16($b, $q + 14)
      $cId = [BitConverter]::ToUInt16($b, $q + 16)
      $q += 18
    }
    $cClass = Read-SzOrOrd $q ([ref]$nx); $q = $nx
    $cTitle = Read-SzOrOrd $q ([ref]$nx); $q = $nx
    $extra = [BitConverter]::ToUInt16($b, $q); $q += 2 + $extra

    $cls = $cClass
    if ($cClass -like "ord*") {
      $ord = [int]($cClass.Substring(3))
      if ($classNames.ContainsKey($ord)) { $cls = $classNames[$ord] } else { $cls = "atom$ord" }
    }
    [void]$controls.Add([ordered]@{
      id = $cId; class = $cls; style = ("0x{0:X8}" -f $cStyle); exStyle = ("0x{0:X8}" -f $cEx)
      x = $cX; y = $cY; cx = $cCx; cy = $cCy; title = $cTitle
    })
  }
  $rec.controls = $controls
  $rec.parsedControls = $controls.Count
  [void]$results.Add($rec)
}

$dir = Split-Path -Parent $OutJson
if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
$results | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $OutJson -Encoding UTF8

Write-Output ("已解析 {0} 个对话框 -> {1}" -f $results.Count, $OutJson)
Write-Output ""
Write-Output "id       style       DS_CENTER  x    y    cx   cy   items/parsed  font"
foreach ($r in $results) {
  $font = if ($r.dsSetFont) { "{0}pt {1}" -f $r.fontPoint, $r.fontFace } else { "-" }
  Write-Output ("{0,-8} {1,-11} {2,-10} {3,-4} {4,-4} {5,-4} {6,-4} {7}/{8,-8} {9}" -f $r.id, $r.style, $r.dsCenter, $r.x, $r.y, $r.cx, $r.cy, $r.items, $r.parsedControls, $font)
}
Write-Output ""
Write-Output "=== 标题（title）一览 ==="
foreach ($r in $results) { Write-Output ("{0,-8} {1}" -f $r.id, $r.title) }
