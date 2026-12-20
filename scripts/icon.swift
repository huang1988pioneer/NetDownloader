import AppKit

let dir = URL(fileURLWithPath: CommandLine.arguments[1])
for size in [16,32,128,256,512] {
    for scale in 1...2 {
        let pixels = size * scale
        let bitmap = NSBitmapImageRep(bitmapDataPlanes:nil, pixelsWide:pixels, pixelsHigh:pixels,
            bitsPerSample:8, samplesPerPixel:4, hasAlpha:true, isPlanar:false,
            colorSpaceName:.deviceRGB, bytesPerRow:0, bitsPerPixel:0)!
        NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep:bitmap)
        let factor = CGFloat(pixels)/1024
        NSGraphicsContext.current!.cgContext.scaleBy(x:factor,y:factor)
        let tile = NSBezierPath(roundedRect:NSRect(x:80,y:80,width:864,height:864),xRadius:200,yRadius:200)
        NSGradient(starting:NSColor(srgbRed:0.05,green:0.17,blue:0.68,alpha:1),
                   ending:NSColor(srgbRed:0.18,green:0.64,blue:1,alpha:1))!.draw(in:tile,angle:65)
        func stroke(_ points:[NSPoint], _ color:NSColor, _ width:CGFloat) {
            let path = NSBezierPath()
            path.lineCapStyle = .round
            path.lineJoinStyle = .round
            path.lineWidth = width
            path.move(to:points[0])
            for point in points.dropFirst() { path.line(to:point) }
            color.setStroke()
            path.stroke()
        }
        stroke([.init(x:254,y:376),.init(x:254,y:266),.init(x:770,y:266),.init(x:770,y:376)],
               NSColor(srgbRed:0.37,green:1,blue:0.87,alpha:1),76)
        stroke([.init(x:512,y:765),.init(x:512,y:422)],.white,96)
        stroke([.init(x:343,y:565),.init(x:512,y:396),.init(x:681,y:565)],.white,96)
        let suffix = scale == 2 ? "@2x" : ""
        try bitmap.representation(using:.png,properties:[:])!.write(to:dir.appendingPathComponent("icon_\(size)x\(size)\(suffix).png"))
    }
}
