Add-Type -AssemblyName PresentationCore,WindowsBase
$visual=New-Object Windows.Media.DrawingVisual
$d=$visual.RenderOpen()
$d.DrawRoundedRectangle([Windows.Media.Brushes]::Black,$null,[Windows.Rect]::new(0,0,64,64),12,12)
$d.DrawGeometry([Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(255,130,61)),$null,[Windows.Media.Geometry]::Parse("M4,14 L14,14 21,35 28,18 36,18 43,35 50,14 60,14 47,50 38,50 32,34 26,50 17,50Z"))
$d.Close()
$bmp=[Windows.Media.Imaging.RenderTargetBitmap]::new(64,64,96,96,[Windows.Media.PixelFormats]::Pbgra32)
$bmp.Render($visual)
$enc=New-Object Windows.Media.Imaging.PngBitmapEncoder
$enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
$stream=New-Object IO.MemoryStream
$enc.Save($stream)
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\..\desktop\mark.ico"))
$writer.Write([byte[]](0,0,1,0,1,0,64,64,0,0,1,0,32,0))
$writer.Write([int]$stream.Length)
$writer.Write([int]22)
$writer.Write($stream.ToArray())
$writer.Close()
$stream.Dispose()
