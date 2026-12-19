# README 用の図 (docs\*.png) を描きます。Windows PowerShell 5.1 で動きます。
#   powershell -ExecutionPolicy Bypass -File tools\make_figures.ps1
# ゲームの画面写真ではなく、説明用のイメージ図です。
# (このファイルは BOM 付き UTF-8 で保存してください。BOM が無いと日本語が化けます。)
param([string]$OutDir = (Join-Path (Split-Path $PSScriptRoot) 'docs'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $OutDir | Out-Null

$fontName = 'Yu Gothic UI'
if (-not ((New-Object System.Drawing.Text.InstalledFontCollection).Families | Where-Object { $_.Name -eq $fontName })) { $fontName = 'Meiryo' }

function New-Color([string]$hex, [int]$a = 255) { $c = [System.Drawing.ColorTranslator]::FromHtml($hex); [System.Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B) }
$Bg = New-Color '#171A21'; $Panel = New-Color '#232833'; $Panel2 = New-Color '#2D3340'; $Line = New-Color '#4A5263'
$Ink = New-Color '#ECEAE4'; $Dim = New-Color '#9AA0AC'; $Gold = New-Color '#FFD66B'; $Blue = New-Color '#7DBEFF'
$Green = New-Color '#8CF28C'; $KeyGrey = New-Color '#3A404D'; $Dark = New-Color '#14161C'; $Red = New-Color '#FF8A7A'

function New-Canvas([int]$w, [int]$h) {
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
  $g.Clear($Bg)
  @{ Bmp = $bmp; G = $g }
}
function Save-Canvas($c, [string]$name) {
  $path = Join-Path $OutDir $name
  $c.G.Dispose(); $c.Bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png); $c.Bmp.Dispose()
  Write-Host "wrote $path"
}
function Get-RoundPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
  $p.CloseFigure(); $p
}
function Add-Box($g, $x, $y, $w, $h, $fill, $r = 10, $border = $null, $bw = 2) {
  $p = Get-RoundPath $x $y $w $h $r
  if ($fill) { $b = New-Object System.Drawing.SolidBrush $fill; $g.FillPath($b, $p); $b.Dispose() }
  if ($border) { $pen = New-Object System.Drawing.Pen $border, $bw; $g.DrawPath($pen, $p); $pen.Dispose() }
  $p.Dispose()
}
# align: Near / Center / Far
function Add-Text($g, [string]$text, $x, $y, $w, $h, $size, $color, [string]$align = 'Near', [switch]$Bold, [string]$valign = 'Center') {
  $style = if ($Bold) { [System.Drawing.FontStyle]::Bold } else { [System.Drawing.FontStyle]::Regular }
  $f = New-Object System.Drawing.Font $fontName, $size, $style, ([System.Drawing.GraphicsUnit]::Pixel)
  $sf = New-Object System.Drawing.StringFormat
  $sf.Alignment = $align; $sf.LineAlignment = $valign
  $b = New-Object System.Drawing.SolidBrush $color
  $g.DrawString($text, $f, $b, (New-Object System.Drawing.RectangleF $x, $y, $w, $h), $sf)
  $b.Dispose(); $f.Dispose(); $sf.Dispose()
}
# a key cap: kind = mod / game / plain
function Add-Key($g, [string]$label, $x, $y, $w, $h, [string]$kind = 'plain', $size = 0) {
  $fill = $KeyGrey; $ink = $Dim; $border = $Line
  if ($kind -eq 'mod') { $fill = $Gold; $ink = $Dark; $border = New-Color '#FFF1C2' }
  if ($kind -eq 'game') { $fill = $Blue; $ink = $Dark; $border = New-Color '#D6ECFF' }
  if ($kind -eq 'cap') { $fill = New-Color '#E9E4D6'; $ink = $Dark; $border = New-Color '#FFFFFF' }
  Add-Box $g $x ($y + 4) $w $h (New-Color '#000000' 90) 8
  Add-Box $g $x $y $w $h $fill 8 $border 2
  if ($size -eq 0) { $size = if ($label.Length -le 2) { $h * 0.5 } else { $h * 0.34 } }
  Add-Text $g $label $x $y $w $h $size $ink 'Center' -Bold
}
function Add-Note($g, [string]$text, $w, $h) {
  Add-Text $g $text 0 ($h - 40) ($w - 24) 30 17 $Dim 'Far'
}

# ====================================================================== 1. keys.png
$W = 1500; $H = 800
$c = New-Canvas $W $H; $g = $c.G
Add-Text $g 'キー早見表' 40 22 600 50 34 $Ink 'Near' -Bold
Add-Key $g '★' 330 30 40 36 'mod' 20
Add-Text $g 'MOD が追加したキー（設定画面で変更できます）' 380 28 520 40 20 $Ink
Add-Key $g ' ' 850 30 40 36 'game'
Add-Text $g 'ゲーム本体のキー（固定）' 900 28 400 40 20 $Ink

$modKeys = @('1', '2', '3', '4', '5', '6', '7', '8', '9', 'T', 'B', 'N', 'F1')
$gameKeys = @('Esc', 'A', 'L', 'H', 'P', 'F', 'Space')
$rows = @(
  @{ X = 0; Keys = @('Esc', '', 'F1', 'F2', 'F3', 'F4', 'F5', 'F6', 'F7', 'F8', 'F9', 'F10', 'F11', 'F12') },
  @{ X = 0; Keys = @('`', '1', '2', '3', '4', '5', '6', '7', '8', '9', '0', '-', '=') },
  @{ X = 28; Keys = @('Q', 'W', 'E', 'R', 'T', 'Y', 'U', 'I', 'O', 'P', '[', ']') },
  @{ X = 46; Keys = @('A', 'S', 'D', 'F', 'G', 'H', 'J', 'K', 'L', ';', "'") },
  @{ X = 76; Keys = @('Z', 'X', 'C', 'V', 'B', 'N', 'M', ',', '.', '/') }
)
$kw = 58; $kh = 54; $gap = 8; $kx = 40; $ky = 110
Add-Box $g ($kx - 18) ($ky - 18) 940 480 $Panel 16 $Line 2
for ($r = 0; $r -lt $rows.Count; $r++) {
  $x = $kx + $rows[$r].X; $y = $ky + $r * ($kh + $gap + 4) + $(if ($r -gt 0) { 14 } else { 0 })
  foreach ($k in $rows[$r].Keys) {
    if ($k -ne '') {
      $kind = if ($modKeys -contains $k) { 'mod' } elseif ($gameKeys -contains $k) { 'game' } else { 'plain' }
      Add-Key $g $k $x $y $kw $kh $kind
    }
    $x += $kw + $gap
  }
}
Add-Key $g 'Space' ($kx + 210) ($ky + 5 * ($kh + $gap + 4) + 14) 420 $kh 'game' 22
Add-Text $g 'テンキーの 1〜9 でも選択肢を選べます' ($kx + 10) ($ky + 416) 600 30 17 $Dim

$lx = 1010; $ly = 100
Add-Text $g '★ MOD のキー' $lx $ly 440 34 22 $Gold 'Near' -Bold
$list = @(@('1〜9', '選択肢を番号で選ぶ', 'mod'), @('T', 'テキスト速度の切り替え', 'mod'), @('B', 'オート戦闘 ON/OFF', 'mod'), @('N', '戦闘速度の切り替え', 'mod'), @('F1', 'キー一覧を表示', 'mod'))
$y = $ly + 44
foreach ($e in $list) { Add-Key $g $e[0] $lx $y 84 38 $e[2] 19; Add-Text $g $e[1] ($lx + 100) $y 380 38 20 $Ink; $y += 48 }
$y += 14
Add-Text $g 'ゲーム本体のキー' $lx $y 440 34 22 $Blue 'Near' -Bold
$y += 44
$list = @(@('A', 'オート送り ON/OFF'), @('Space', 'オート送りを解除'), @('L', '会話ログ'), @('H', '次の選択肢までスキップ'), @('F', '戦闘を最後までスキップ'), @('P', 'クイックセーブ'), @('Esc', 'メニュー／閉じる'))
foreach ($e in $list) { Add-Key $g $e[0] $lx $y 84 38 'game' 19; Add-Text $g $e[1] ($lx + 100) $y 380 38 20 $Ink; $y += 48 }
Add-Box $g 22 640 940 96 $Panel2 12
Add-Text $g "★ のキー（T・B・N・F1）は、ゲームの設定画面の「キー設定」タブで好きなキーに変えられます。`n数字キー 1〜9 とゲーム本体のキーは固定です。" 44 648 900 80 19 $Ink
Save-Canvas $c 'keys.png'

# ====================================================================== 2. key-settings.png
$W = 1600; $H = 900
$c = New-Canvas $W $H; $g = $c.G
Add-Box $g 30 30 1540 800 $Panel 18 $Line 2
Add-Text $g '設定' 70 50 300 56 38 $Ink 'Near' -Bold
# tabs
$tabs = @('視覚調整', '聴覚調整', 'キー設定')
for ($i = 0; $i -lt 3; $i++) {
  $ty = 150 + $i * 78
  if ($i -eq 2) { Add-Box $g 60 $ty 270 62 (New-Color '#3B3524') 10 $Gold 3; Add-Text $g $tabs[$i] 90 $ty 230 62 26 $Gold 'Near' -Bold }
  else { Add-Box $g 60 $ty 270 62 $Panel2 10; Add-Text $g $tabs[$i] 90 $ty 230 62 26 $Dim }
}
# list
$x0 = 370; $w0 = 1160; $y = 132; $rh = 54; $step = 60
Add-Text $g '★の行をクリック → 新しいキーを押すと変更できます。　Esc：やめる　Delete：キーなし' $x0 $y $w0 40 19 $Dim
$y += 50
$items = @(
  @('★ オート戦闘 ON/OFF', 'B', 'mod', $false),
  @('★ 戦闘速度の切り替え', 'N', 'wait', $false),
  @('★ テキスト速度の切り替え', 'T', 'mod', $false),
  @('★ キー一覧を表示', 'F1', 'mod', $false),
  @('★ 選択肢を番号で選ぶ（固定）', '1〜9', 'cap', $true),
  @('オート送り ON/OFF（固定）', 'A', 'cap', $true),
  @('オート送りを解除（固定）', 'Space', 'cap', $true),
  @('会話ログ（固定）', 'L', 'cap', $true),
  @('次の選択肢までスキップ（固定）', 'H', 'cap', $true)
)
$waitY = 0
foreach ($it in $items) {
  if ($it[2] -eq 'wait') {
    $waitY = $y
    Add-Box $g $x0 $y $w0 $rh (New-Color '#4A4226') 8 $Gold 3
    Add-Text $g $it[0] ($x0 + 30) $y 600 $rh 24 $Gold 'Near' -Bold
    Add-Text $g '新しいキーを押してください…　Esc：やめる　Delete：キーなし' ($x0 + 420) $y ($w0 - 450) $rh 20 $Gold 'Far'
  } else {
    Add-Box $g $x0 $y $w0 $rh $Panel2 8
    Add-Text $g $it[0] ($x0 + 30) $y 700 $rh 24 $(if ($it[3]) { $Dim } else { $Ink })
    $kwid = if ($it[1].Length -le 2) { 46 } else { 30 + 15 * $it[1].Length }
    Add-Key $g $it[1] ($x0 + $w0 - 40 - $kwid) ($y + 6) $kwid 40 $(if ($it[3]) { 'plain' } else { 'cap' }) 20
  }
  $y += $step
}
Add-Box $g 1080 766 220 48 $Panel2 10 $Line 2; Add-Text $g '初期設定に戻す' 1080 766 220 48 20 $Ink 'Center'
Add-Box $g 1320 766 200 48 $Panel2 10 $Line 2; Add-Text $g '戻る' 1320 766 200 48 20 $Ink 'Center'
# callouts
function Add-Step($g, [string]$n, [string]$text, $x, $y, $w) {
  Add-Box $g $x $y $w 44 (New-Color '#101217' 235) 22 $Red 2
  Add-Text $g $n ($x + 8) $y 40 44 24 $Red 'Center' -Bold
  Add-Text $g $text ($x + 50) $y ($w - 56) 44 19 $Ink
}
Add-Step $g '①' '「キー設定」タブを開く' 60 400 290
Add-Step $g '②' '★の行をクリック' 650 ($waitY - 52) 230
Add-Step $g '③' '割り当てたいキーを押す（すぐ保存されます）' 900 ($waitY + 58) 470
Add-Text $g 'イメージ図です。実際の画面はゲーム本体のデザインで表示されます。' 0 846 ($W - 30) 34 18 $Dim 'Far'
Save-Canvas $c 'key-settings.png'

# ====================================================================== 3. level-info.png
$W = 1600; $H = 900
$c = New-Canvas $W $H; $g = $c.G
function Add-Frame($g, [string]$title, $x, $y, $w, $h) {
  Add-Box $g $x $y $w $h $Panel 16 $Line 2
  Add-Text $g $title ($x + 24) ($y + 12) ($w - 48) 40 24 $Ink 'Near' -Bold
}
function Add-Bar($g, $x, $y, $w, $h, [single]$ratio, $color) {
  Add-Box $g $x $y $w $h $Dark 3
  if ($ratio -gt 0) { Add-Box $g $x $y ([Math]::Max(6, $w * $ratio)) $h $color 3 }
}
# A: battle
Add-Frame $g '① 戦闘中：敵のレベル' 30 30 755 400
$ex = @(150, 400, 630)
$lvs = @('Lv.10', 'Lv.15', 'Lv.10')
for ($i = 0; $i -lt 3; $i++) {
  $cx = 30 + $ex[$i]
  Add-Text $g $lvs[$i] ($cx - 85) 118 120 30 24 $Gold 'Near' -Bold
  Add-Bar $g ($cx - 85) 152 170 10 0.8 (New-Color '#E05A4E')
  Add-Bar $g ($cx - 85) 168 170 8 0.6 (New-Color '#8A7CF0')
  $pen = New-Object System.Drawing.Pen $Line, 3; $pen.DashStyle = 'Dash'
  $g.DrawEllipse($pen, $cx - 55, 200, 110, 130); $pen.Dispose()
  Add-Text $g '敵' ($cx - 55) 200 110 130 30 $Dim 'Center'
}
Add-Text $g '敵の HP バーの上に「Lv.◯」が付きます。' 54 356 700 30 19 $Ink
Add-Text $g '設定で味方にも表示できます（AllyLevelInBattle）。' 54 386 700 28 17 $Dim
# B: formation
Add-Frame $g '② 戦闘準備の画面：これから戦う敵' 815 30 755 400
Add-Box $g 845 96 200 50 $Panel2 8; Add-Text $g '戦闘準備' 845 96 200 50 22 $Ink 'Center'
Add-Text $g '敵 Lv 15・10・15・20' 1070 96 300 50 26 $Ink 'Near' -Bold
Add-Text $g '目安 Lv 22' 1370 96 190 50 26 $Gold 'Near' -Bold
for ($i = 0; $i -lt 4; $i++) { Add-Box $g (860 + $i * 172) 176 152 150 $Panel2 10 $Line 1; Add-Text $g '味方' (860 + $i * 172) 176 152 150 22 $Dim 'Center' }
Add-Text $g '画面の上に、敵全員のレベルと目安レベルが出ます。' 839 356 700 30 19 $Ink
Add-Text $g '目安 Lv ＝ 敵のレベルと、敵の能力値に並ぶ主人公のレベルの高いほう。' 839 386 720 28 17 $Dim
# C: request window
Add-Frame $g '③ マップの依頼ウィンドウ' 30 460 755 400
Add-Box $g 60 520 420 316 $Panel2 12 $Line 2
Add-Box $g 78 532 46 46 $Dark 6
Add-Text $g '通天塔・ゴブリン掃討' 136 526 336 32 22 $Ink 'Near' -Bold
Add-Box $g 138 560 56 24 $Dark 5; Add-Text $g '普通' 138 560 56 24 15 $Gold 'Center' -Bold
Add-Box $g 202 560 92 24 $Dark 5; Add-Text $g '推奨Lv 8' 202 560 92 24 15 $Red 'Center' -Bold
Add-Box $g 84 598 372 86 $Dark 6; Add-Text $g '（イラスト）' 84 598 372 86 18 $Dim 'Center'
Add-Text $g '依頼の説明文がここに入ります。依頼の説明文がここに入ります。' 84 692 372 64 16 $Dim 'Near' -valign 'Near'
Add-Box $g 150 780 240 40 (New-Color '#5A4A2A') 8 $Gold 2; Add-Text $g 'イベント開始' 150 780 240 40 19 $Ink 'Center'
Add-Text $g "難易度（普通など）の右に出ます。" 500 520 280 28 17 $Dim 'Near'
Add-Text $g "戦闘がある依頼：`n　推奨Lv ◯" 506 556 270 54 19 $Ink 'Near' -valign 'Near'
Add-Text $g "届いていれば" 524 608 110 24 16 $Green 'Near'
Add-Text $g "足りなければ" 634 608 120 24 16 $Red 'Near'
Add-Text $g "通天塔・試練：`n　推奨Lv＝階数" 506 644 270 54 19 $Ink 'Near' -valign 'Near'
Add-Text $g "戦闘のない依頼：`n　戦闘なし" 506 708 270 54 19 $Ink 'Near' -valign 'Near'
Add-Text $g "派遣の依頼：何も足しません" 506 776 270 28 17 $Dim 'Near'
# D: dispatch + exploration
Add-Frame $g '④ 派遣の推奨能力値 ／ ⑤ 探索画面' 815 460 755 400
$attrs = @(@('敏捷', '40 / 25', 0.8, $true), @('意志', '18 / 25', 0.36, $false), @('筋力', '15 / 15', 0.3, $true))
for ($i = 0; $i -lt 3; $i++) {
  $ay = 524 + $i * 62
  Add-Box $g 845 $ay 30 30 $Panel2 6
  Add-Text $g $attrs[$i][0] 886 $ay 140 30 21 $Ink
  Add-Text $g $attrs[$i][1] 1060 $ay 150 30 21 $(if ($attrs[$i][3]) { $Green } else { $Ink }) 'Far' -Bold
  Add-Bar $g 845 ($ay + 38) 365 7 $attrs[$i][2] $(if ($attrs[$i][3]) { $Green } else { $Blue })
}
Add-Text $g "派遣：バーの横に`n「今の合計 / 推奨値」。`n届くと緑になります。" 1240 520 320 100 19 $Ink 'Near' -valign 'Near'
Add-Box $g 845 724 700 70 $Panel2 10 $Line 1
Add-Text $g 'Day 48　グリフォン討伐戦' 865 724 330 70 21 $Ink
Add-Text $g '敵 Lv 1〜10' 1215 728 170 32 20 $Ink 'Center' -Bold
Add-Text $g '目安 Lv 15' 1215 758 170 32 20 $Gold 'Center' -Bold
Add-Text $g '探索進行度 3/24' 1385 724 150 70 17 $Dim 'Center'
Add-Text $g '探索：上のバーに、その探索で出る敵のレベルと目安レベル。' 845 804 700 30 19 $Ink
Add-Text $g 'イメージ図です。実際の画面はゲーム本体のデザインで表示されます。' 0 864 ($W - 30) 30 18 $Dim 'Far'
Save-Canvas $c 'level-info.png'
