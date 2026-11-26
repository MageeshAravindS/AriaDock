$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
[xml]$svg=Get-Content "$PSScriptRoot\AriaDock.svg" -Raw
$visual=[Windows.Media.DrawingVisual]::new()
$ctx=$visual.RenderOpen()
# Both masks cover a solid color rectangle. Draw their filled silhouettes in SVG paint order.
$ctx.PushTransform([Windows.Media.ScaleTransform]::new(32,32))
foreach($layer in $svg.SelectNodes('//*[local-name()="g" and @mask]')){
 $maskId=$layer.GetAttribute('mask') -replace '^url\(#|\)$',''
 $use=$svg.SelectSingleNode("//*[@id='$maskId']/*[local-name()='use']")
 $id=$use.GetAttribute('href','http://www.w3.org/1999/xlink').Substring(1)
 $path=$svg.SelectSingleNode("//*[@id='$id']")
 $x=0;$y=0
 for($node=$layer.ParentNode;$node -is [Xml.XmlElement];$node=$node.ParentNode){
  if($node.GetAttribute('transform') -match '^translate\(([-\d.]+) ([-\d.]+)\)$'){$x+=[double]$Matches[1];$y+=[double]$Matches[2]}
 }
 $ctx.PushTransform([Windows.Media.TranslateTransform]::new($x,$y))
 $brush=[Windows.Media.BrushConverter]::new().ConvertFromString($layer.GetAttribute('fill'))
 $ctx.DrawGeometry($brush,$null,[Windows.Media.Geometry]::Parse($path.GetAttribute('d')))
 $ctx.Pop()
}
$ctx.Pop();$ctx.Close()
$b=[Windows.Media.Imaging.RenderTargetBitmap]::new(768,768,96,96,[Windows.Media.PixelFormats]::Pbgra32);$b.Render($visual)
$png=[Windows.Media.Imaging.PngBitmapEncoder]::new();$png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b))
$temp=[IO.Path]::GetTempFileName()
try {
 $out=[IO.File]::Create($temp);try{$png.Save($out)}finally{$out.Dispose()}
 python -c "from PIL import Image; import sys; Image.open(sys.argv[1]).convert('RGBA').save(sys.argv[2],sizes=[(s,s) for s in (16,20,24,32,40,48,64,128,256)])" $temp "$PSScriptRoot\AriaDock.ico"
 if($LASTEXITCODE){throw 'Icon encoding failed'}
}finally{[IO.File]::Delete($temp)}

