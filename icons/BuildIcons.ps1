$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$writer=New-Object Resources.ResourceWriter ([IO.Path]::Combine($pwd,'icons','buttons.resources'))
try {
 foreach($file in Get-ChildItem icons\*.svg) {
  [xml]$xml=Get-Content $file.FullName -Raw
  $vb=$xml.DocumentElement.GetAttribute('viewBox').Split(' ');$w=[double]$vb[2];$h=[double]$vb[3]
  foreach($size in 16,20,24,28,32,40,48,64){
   $visual=New-Object Windows.Media.DrawingVisual;$ctx=$visual.RenderOpen()
   $scale=($size-2)/[Math]::Max($w,$h)
   $ctx.PushTransform([Windows.Media.TranslateTransform]::new(($size-$w*$scale)/2,($size-$h*$scale)/2))
   $ctx.PushTransform([Windows.Media.ScaleTransform]::new($scale,$scale))
   $color=if($file.BaseName -eq 'adddownload'){[Windows.Media.Brushes]::White}else{[Windows.Media.BrushConverter]::new().ConvertFromString('#273E62')}
   foreach($p in $xml.SelectNodes('//*[local-name()="path"]')){
    $geometry=[Windows.Media.Geometry]::Parse($p.GetAttribute('d'))
    if($geometry.IsFrozen){$geometry=$geometry.Clone()}
    if($p.GetAttribute('fill-rule') -ne 'evenodd'){$geometry.FillRule='Nonzero'}
    $pen=$null;$fill=$color
    if($p.HasAttribute('stroke')){
     $fill=$null;$pen=[Windows.Media.Pen]::new($color,[double]$p.GetAttribute('stroke-width'));$pen.StartLineCap='Round';$pen.EndLineCap='Round';$pen.LineJoin='Round'
    }
    $ctx.DrawGeometry($fill,$pen,$geometry)
   }
   $ctx.Pop();$ctx.Pop();$ctx.Close()
   $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32);$bitmap.Render($visual)
   $png=[Windows.Media.Imaging.PngBitmapEncoder]::new();$png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
   $stream=[IO.MemoryStream]::new();$png.Save($stream);$writer.AddResource(($file.BaseName+'-'+$size),$stream.ToArray());$stream.Dispose()
  }
 }
}finally{$writer.Close()}
