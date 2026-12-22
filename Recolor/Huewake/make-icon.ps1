# Draws Huewake.ico (all sizes) and Logo.png. Usage: pwsh -File make-icon.ps1
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
function Col($c){ [Windows.Media.ColorConverter]::ConvertFromString($c) }
function Bru($c){ [Windows.Media.SolidColorBrush]::new((Col $c)) }
function Pt($x,$y){ [Windows.Point]::new($x,$y) }
function Geo($s){ [Windows.Media.Geometry]::Parse($s) }
function Grad($a,$b,$x1,$y1,$x2,$y2,$mid){ $g=[Windows.Media.LinearGradientBrush]::new(); $g.StartPoint=Pt $x1 $y1; $g.EndPoint=Pt $x2 $y2; $g.GradientStops.Add([Windows.Media.GradientStop]::new((Col $a),0)); if($mid){ $g.GradientStops.Add([Windows.Media.GradientStop]::new((Col $mid),.5)) }; $g.GradientStops.Add([Windows.Media.GradientStop]::new((Col $b),1)); $g }
function P($r,$deg){ $a=$deg*[math]::PI/180; [string]::Format([cultureinfo]::InvariantCulture,'{0:0.##},{1:0.##}',(128+$r*[math]::Cos($a)),(128+$r*[math]::Sin($a))) }
# right side top to bottom, then left side bottom to top
$tones='#5CF2E3','#4DC6F1','#3F9BFF','#5F86FF','#8070FF','#A05CFF'
$grays='#3E434F','#535967','#6A7080','#838999','#9CA2B0','#B4BAC7'
function Art($dc,[int]$size){
  $small=$size -le 24; $px=256/$size
  $line=if($size -eq 160){8}elseif($size -le 64){1.3*$px}else{7} # Logo.png (160) is shown at 40
  $per=if($small){3}else{6}; $step=180/$per; $out=if($small){108}else{98}; $in=if($small){52}else{56}; $gap=if($small){0}else{2}; $dot=if($small){0}else{36}
  foreach($side in 0,1){ # 0 = color on the right, 1 = black and white on the left
    $dc.PushClip([Windows.Media.RectangleGeometry]::new([Windows.Rect]::new($(if($side){0}else{128}),0,128,256)))
    for($i=0;$i -lt $per;$i++){ $a=$side*180+$i*$step-90; $k=[int][math]::Floor($i*5/($per-1)); $c=if($side){$grays[$k]}else{$tones[$k]}
      $g0=if($i){$gap}else{0}; $g1=if($i -lt $per-1){$gap}else{0} # no dark gap where the two halves meet
      $dc.DrawGeometry((Bru $c),$null,(Geo "M$(P $out ($a+$g0)) A$out,$out 0 0 1 $(P $out ($a+$step-$g1)) L$(P $in ($a+$step-$g1*1.6)) A$in,$in 0 0 0 $(P $in ($a+$g0*1.6)) Z")) }
    if($dot){ $b=if($side){Bru '#A4AAB8'}else{Grad '#5CF2E3' '#A05CFF' .5 0 .5 1 '#3F9BFF'}; $dc.DrawEllipse($b,$null,(Pt 128 128),$dot,$dot) }
    $dc.Pop() }
  # the white line only lies on the ring and on the dot, never beside or between them
  $on=[Windows.Media.Geometry]::Combine([Windows.Media.EllipseGeometry]::new((Pt 128 128),$out,$out),[Windows.Media.EllipseGeometry]::new((Pt 128 128),$in,$in),'Exclude',$null)
  if($dot){ $on=[Windows.Media.Geometry]::Combine($on,[Windows.Media.EllipseGeometry]::new((Pt 128 128),$dot,$dot),'Union',$null) }
  $dc.PushClip($on); $dc.DrawRectangle([Windows.Media.Brushes]::White,$null,[Windows.Rect]::new(128-$line/2,0,$line,256)); $dc.Pop()
}
function Draw($dc,[int]$size){ $dc.PushTransform([Windows.Media.ScaleTransform]::new($size/256,$size/256)); $box=[Windows.Media.RectangleGeometry]::new([Windows.Rect]::new(6,6,244,244),56,56)
  $dc.DrawGeometry((Grad '#1B3F8F' '#060D26' .2 0 .8 1),$null,$box); Art $dc $size
  if($size -gt 32){ $dc.DrawGeometry($null,[Windows.Media.Pen]::new((Grad '#6F9BE8' '#14265C' 0 0 0 1),3),$box) }; $dc.Pop() }
function Render([int]$size){ $v=[Windows.Media.DrawingVisual]::new(); $d=$v.RenderOpen(); Draw $d $size; $d.Close(); $b=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32); $b.Render($v); $b }
function SavePng($bmp,$stream){ $e=[Windows.Media.Imaging.PngBitmapEncoder]::new(); $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp)); $e.Save($stream) }$sizes = 16, 18, 20, 24, 32, 40, 48, 64, 128, 256
$pics = foreach ($s in $sizes) { $m = [IO.MemoryStream]::new(); SavePng (Render $s) $m; , $m.ToArray() }
$f = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\Huewake.ico"))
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
