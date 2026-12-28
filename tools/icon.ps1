Add-Type -AssemblyName System.Drawing
function Write-DictationIcon([string]$path, [bool]$recording) {
    $images = @{}
    $sizes = @(16,20,24,32,48,64,128,256)
    foreach ($size in $sizes) {
        $image = New-Object Drawing.Bitmap $size,$size
        $g = [Drawing.Graphics]::FromImage($image)
        $g.SmoothingMode = 'AntiAlias'
        $g.ScaleTransform(($size / 100.0),($size / 100.0))
        $ink = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#121212'))
        $red = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#e73b2c'))
        $paper = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#f3efe6'))
        $shape = New-Object Drawing.Drawing2D.GraphicsPath
        $shape.AddArc(0,0,32,32,180,90); $shape.AddArc(68,0,32,32,270,90)
        $shape.AddArc(68,68,32,32,0,90); $shape.AddArc(0,68,32,32,90,90); $shape.CloseFigure()
        if ($recording) { $g.FillPath($red,$shape) } else { $g.FillPath($ink,$shape) }
        $mic = if ($recording) { $paper } else { $red }
        if (!$recording) {
            $letter = New-Object Drawing.Drawing2D.GraphicsPath
            $font = New-Object Drawing.FontFamily 'Georgia'
            $letter.AddString([string][char]0x041A,$font,3,76,(New-Object Drawing.PointF 0,0),[Drawing.StringFormat]::GenericTypographic)
            $bounds=$letter.GetBounds()
            $matrix=New-Object Drawing.Drawing2D.Matrix
            $matrix.Translate(12,18); $matrix.Scale((60/$bounds.Width),(64/$bounds.Height)); $matrix.Translate(-$bounds.X,-$bounds.Y)
            $letter.Transform($matrix); $matrix.Dispose()
            $g.FillPath($paper,$letter)
            $letter.Dispose(); $font.Dispose()
        }
        if ($recording) { $g.TranslateTransform(50,50); $g.ScaleTransform(1.4,1.4); $g.TranslateTransform(-80,-55) }
        else { $g.TranslateTransform(69,60); $g.ScaleTransform(0.9,0.9); $g.TranslateTransform(-80,-55) }
        $pen=New-Object Drawing.Pen $mic,5
        $pen.StartCap='Round'; $pen.EndCap='Round'
        $g.FillEllipse($mic,72,29,16,16); $g.FillRectangle($mic,72,37,16,14); $g.FillEllipse($mic,72,43,16,16)
        $g.DrawArc($pen,65,36,30,30,0,180)
        $g.DrawLine($pen,80,67,80,78); $g.DrawLine($pen,73,78,87,78)
        $pen.Dispose()
        $mem = New-Object IO.MemoryStream
        $image.Save($mem,[Drawing.Imaging.ImageFormat]::Png)
        $images[$size] = $mem.ToArray()
        $image.Dispose(); $mem.Dispose(); $shape.Dispose(); $g.Dispose()
        $ink.Dispose(); $red.Dispose(); $paper.Dispose()
    }
    $writer = New-Object IO.BinaryWriter ([IO.File]::Create($path))
    try {
        $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
        $offset = 6+16*$sizes.Count
        foreach ($size in $sizes) {
            $writer.Write([byte]($size%256)); $writer.Write([byte]($size%256)); $writer.Write([uint16]0)
            $writer.Write([uint16]1); $writer.Write([uint16]32)
            $writer.Write([int]$images[$size].Length); $writer.Write([int]$offset)
            $offset += $images[$size].Length
        }
        foreach ($size in $sizes) { $writer.Write([byte[]]$images[$size]) }
    } finally { $writer.Dispose() }
}
Write-DictationIcon "$PWD\.build\app.ico" $false
Write-DictationIcon "$PWD\.build\record.ico" $true
