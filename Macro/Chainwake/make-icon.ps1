# Draws Chainwake.ico (all sizes) and Logo.png. Usage: pwsh -File make-icon.ps1
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
function Col($c){ [Windows.Media.ColorConverter]::ConvertFromString($c) }
function Grad($a,$b,$x1,$y1,$x2,$y2){ $g=[Windows.Media.LinearGradientBrush]::new(); $g.StartPoint=[Windows.Point]::new($x1,$y1); $g.EndPoint=[Windows.Point]::new($x2,$y2); $g.GradientStops.Add([Windows.Media.GradientStop]::new((Col $a),0)); $g.GradientStops.Add([Windows.Media.GradientStop]::new((Col $b),1)); $g }
# Phosphor Icons, link (bold), MIT license: icons-license.txt
$link=[Windows.Media.Geometry]::Parse('F1 M117.18,188.74a12,12,0,0,1,0,17l-5.12,5.12A58.26,58.26,0,0,1,70.6,228h0A58.62,58.62,0,0,1,29.14,127.92L63.89,93.17a58.64,58.64,0,0,1,98.56,28.11,12,12,0,1,1-23.37,5.44,34.65,34.65,0,0,0-58.22-16.58L46.11,144.89A34.62,34.62,0,0,0,70.57,204h0a34.41,34.41,0,0,0,24.49-10.14l5.11-5.12A12,12,0,0,1,117.18,188.74ZM226.83,45.17a58.65,58.65,0,0,0-82.93,0l-5.11,5.11a12,12,0,0,0,17,17l5.12-5.12a34.63,34.63,0,1,1,49,49L175.1,145.86A34.39,34.39,0,0,1,150.61,156h0a34.63,34.63,0,0,1-33.69-26.72,12,12,0,0,0-23.38,5.44A58.64,58.64,0,0,0,150.56,180h.05a58.28,58.28,0,0,0,41.47-17.17l34.75-34.75a58.62,58.62,0,0,0,0-82.91Z')
function Draw($dc,[int]$size){ $dc.PushTransform([Windows.Media.ScaleTransform]::new($size/256,$size/256)); $box=[Windows.Media.RectangleGeometry]::new([Windows.Rect]::new(6,6,244,244),56,56)
  $dc.DrawGeometry((Grad '#3C5049' '#151C1A' .2 0 .8 1),$null,$box)
  $k=if($size -le 24){.9}else{.78}; $fill=Grad '#C4F5DF' '#6FA893' 1 0 0 1
  $dc.PushTransform([Windows.Media.ScaleTransform]::new($k,$k,128,128)); $pen=if($size -le 24){[Windows.Media.Pen]::new($fill,8)}else{$null}; $dc.DrawGeometry($fill,$pen,$link); $dc.Pop()
  if($size -gt 32){ $dc.DrawGeometry($null,[Windows.Media.Pen]::new((Grad '#7FA596' '#25302D' 0 0 0 1),3),$box) }; $dc.Pop() }
function Render([int]$size){ $v=[Windows.Media.DrawingVisual]::new(); $d=$v.RenderOpen(); Draw $d $size; $d.Close(); $b=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32); $b.Render($v); $b }
function SavePng($bmp,$stream){ $e=[Windows.Media.Imaging.PngBitmapEncoder]::new(); $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp)); $e.Save($stream) }
$sizes = 16, 18, 20, 24, 32, 40, 48, 64, 128, 256
$pics = foreach ($s in $sizes) { $m = [IO.MemoryStream]::new(); SavePng (Render $s) $m; , $m.ToArray() }
$f = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\Chainwake.ico"))
$f.Write([uint16]0); $f.Write([uint16]1); $f.Write([uint16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $d = [byte]($sizes[$i] % 256)
    $f.Write($d); $f.Write($d); $f.Write([uint16]0); $f.Write([uint16]1); $f.Write([uint16]32)
    $f.Write([uint32]$pics[$i].Length); $f.Write([uint32]$at); $at += $pics[$i].Length
}
foreach ($p in $pics) { $f.Write([byte[]]$p) }
$f.Close()
$o = [IO.File]::Create("$PSScriptRoot\Logo.png"); SavePng (Render 160) $o; $o.Close()
