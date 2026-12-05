using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InfiniteEnergy.Camera;

internal static class CameraFocusMarkerChecks
{
    private static float[][] Frame(Vector3 eye, Vector3 forward, float aspect=1)
    {
        forward=Vector3.Normalize(forward);
        var right=Vector3.Normalize(Vector3.Cross(forward,Vector3.UnitY));
        var up=Vector3.Cross(right,forward);
        // The game's projection plane uses top-left rays, then U and V spans.
        var result=new float[39][];
        float[] V(Vector3 v)=>new[]{v.X,v.Y,v.Z};
        result[17]=V(eye);result[34]=V(right*2*aspect);result[36]=V(-up*2);
        result[38]=V(forward-right*aspect+up);
        return result;
    }
    internal static void Run(Action<bool,string> check,string output)
    {
        byte[] source=CameraFilterChecks.Source(worldFrame:true);
        var target=new CameraFocusMarker(0,0,10,1,65536);
        const int size=200;
        byte[] shader=CameraSceneShader.Build(source,new(0,0,size,size),size,size,marker:target);
        float[] color={.32f,.43f,.51f,.7f};
        float[] Pixel(float x,float y,float[][] frame)=>CameraFilterChecks.Grade(shader,color,
            new[]{x/size,y/size},outputWidth:size,outputHeight:size,worldFrame:frame);
        bool Changed(float x,float y,float[][] frame)=>!Pixel(x,y,frame).SequenceEqual(color);
        var near=Frame(new(0,0,5),Vector3.UnitZ);var far=Frame(Vector3.Zero,Vector3.UnitZ);
        var offset=Frame(new(2,0,0),Vector3.UnitZ);
        check(Changed(100,100,near)&&Changed(100,100,far)&&!Changed(100,100,offset)
            &&Changed(120,100,offset),"world target follows camera projection and does not remain a center crosshair when the eye moves sideways");
        int Span(float[][] frame)=>Enumerable.Range(0,size).Count(x=>Changed(x+.5f,100,frame));
        int nearSpan=Span(near),farSpan=Span(far);
        check(nearSpan>farSpan && nearSpan>=farSpan*1.7f,
            "fixed world radius grows with proximity instead of retaining a fixed pixel size");
        check(!Changed(100,100,Frame(new(0,0,20),Vector3.UnitZ))
            &&!Changed(10,10,near),"world sphere behind the eye and rays outside its volume leave the scene unchanged");
        float[] WarpedPixel(float[] screenUv,float[] sceneUv,float[][] frame)=>CameraFilterChecks.Grade(shader,color,screenUv,
            outputWidth:size,outputHeight:size,worldFrame:frame,sceneUv:sceneUv);
        check(!WarpedPixel(new[]{.58f,.44f},new[]{.5f,.5f},far).SequenceEqual(color)
            &&WarpedPixel(new[]{.5f,.5f},new[]{.58f,.44f},far).SequenceEqual(color),
            "world marker follows the native scene sample through lens warping instead of the unwarped output pixel");
        bool anchored=true;
        foreach(float angle in new[]{-.8f,-.3f,0,.4f,.9f})
        {
            Vector3 eye=new(MathF.Sin(angle)*6,2,10-MathF.Cos(angle)*8),exact=Vector3.Normalize(new Vector3(0,0,10)-eye);
            Vector3 eased=Vector3.Normalize(exact+new Vector3(.15f,0,0));
            var frame=Frame(eye,eased);var right=Vector3.Normalize(Vector3.Cross(eased,Vector3.UnitY));var up=Vector3.Cross(right,eased);
            float depth=Vector3.Dot(exact,eased);
            float[] sceneUv={.5f+Vector3.Dot(exact,right)/(2*depth),.5f-Vector3.Dot(exact,up)/(2*depth)};
            float[] screenUv={sceneUv[0]+.09f,sceneUv[1]-.06f};
            anchored&=!WarpedPixel(screenUv,sceneUv,frame).SequenceEqual(color);
        }
        check(anchored,"one immutable world target stays attached to scene pixels during an orbit with eased orientation and native lens offsets");
        var orbit=Frame(new(5,2,2),new(-5,-2,8));
        check(!Pixel(100,100,far).SequenceEqual(Pixel(100,100,orbit)),
            "world axis rings rotate with viewing direction instead of facing the camera as a billboard");
        bool safe=true;
        foreach(var frame in new[]{near,far,offset,orbit,Frame(new(0,0,9.6f),Vector3.UnitZ),Frame(new(0,0,-190),Vector3.UnitZ)})
        foreach(var (x,y) in new[]{(100f,100f),(0f,0f),(99f,102f),(199f,199f)})
        {var pixel=Pixel(x,y,frame);safe &=pixel.All(float.IsFinite)&&pixel[3]==color[3];}
        check(safe,"generated world geometry preserves alpha and finite output over near, far and oblique rays");
        byte[] through=CameraSceneShader.Build(source,new(0,0,size,size),size,size,marker:target with {SeeThrough=true});
        float[] DepthPixel(byte[] code,float depth,float dx=0,float dy=0)=>CameraFilterChecks.Grade(code,
            new[]{color[0],color[1],color[2],depth/1000},new[]{.5f+dx/size,.5f+dy/size},
            outputWidth:size,outputHeight:size,worldFrame:far);
        var occluded=DepthPixel(shader,5);var visible=DepthPixel(shader,15);var xray=DepthPixel(through,5);
        check(occluded.Take(3).SequenceEqual(color.Take(3)) && !visible.Take(3).SequenceEqual(color.Take(3))
            && !xray.Take(3).SequenceEqual(color.Take(3)),
            "opaque geometry hides the world sphere only when see-through is disabled");
        check(visible.Take(3).SequenceEqual(DepthPixel(through,15).Take(3)) && visible[3]==.015f && xray[3]==.005f,
            "visibility mode changes only occlusion and preserves the native depth alpha");
        check(Pixel(100,100,far)[0]>2.5f && Pixel(100,100,far)[1]>2.6f,
            "sphere ring emissive contribution is raised by 25 percent over the earlier marker");
        var edgePixels=new List<bool>();
        for(float dx=-2.5f;dx<=2.5f;dx+=.25f)
            edgePixels.Add(!DepthPixel(shader,9.73f,dx).Take(3).SequenceEqual(color.Take(3)));
        check(edgePixels.Any(v=>v)&&edgePixels.Any(v=>!v),
            "sphere intersections are depth tested per pixel so a foreground surface can partially occlude it");
        byte[] oblique=CameraSceneShader.Build(source,new(0,0,size,size),size,size,marker:target with {X=5});
        var offAxis=CameraFilterChecks.Grade(oblique,new[]{color[0],color[1],color[2],.0105f},new[]{.25f,.5f},
            outputWidth:size,outputHeight:size,worldFrame:far);
        check(!offAxis.Take(3).SequenceEqual(color.Take(3)),
            "off-axis depth uses view-plane Z rather than the longer world ray distance");
        foreach(var (w,h) in new[]{(1920,1008),(2560,1440),(1008,1920),(1280,720)})
        {
            byte[] shaped=CameraSceneShader.Build(source,new(0,0,w,h),w,h,marker:target);
            var frame=Frame(new(0,0,5),Vector3.UnitZ,(float)w/h);
            float[] At(float dx,float dy)=>CameraFilterChecks.Grade(shaped,color,new[]{.5f+dx/w,.5f+dy/h},
                outputWidth:w,outputHeight:h,worldFrame:frame);
            check(!At(0,0).SequenceEqual(color) && At(h*.04f,0).SequenceEqual(color)
                && At(0,h*.04f).SequenceEqual(color),"world sphere uses native viewport aspect without stretching at "+w+"x"+h);
        }
        var crop=CameraAspects.Crop(1920,1008,CameraAspect.Square);
        var pro=CameraProfessional.Default with {Enabled=true,Contrast=40,Guides=CameraGuides.Thirds};
        byte[] combined=CameraSceneShader.Build(source,crop,1920,1008,100,CameraFilter.Sketch,pro,
            quality:new(){Enabled=true,Detail=65},marker:target);
        var words=new List<(int Op,uint[] A)>();
        for(int at=20;at<combined.Length;)
        {
            uint word=BitConverter.ToUInt32(combined,at);int n=(int)(word>>16);
            var args=new uint[n-1];Buffer.BlockCopy(combined,at+4,args,0,args.Length*4);words.Add(((int)(word&65535),args));at+=n*4;
        }
        uint helper=words.Last(i=>i.Op==54).A[1];
        check(words.Count(i=>i.Op==57 && i.A[2]==helper)==7
            && words.Any(i=>i.Op==87 && i.A[1]==40 && i.A[2]==22),
            "world geometry composes after grading in scene samples while preserving native HUD sampling");
        var rawAlpha=words.Where(i=>i.Op==81 && i.A[3]==3).ToDictionary(i=>i.A[1],i=>i.A[2]);
        var markedCalls=words.Where(i=>i.Op==57 && i.A[2]==helper).ToArray();
        var bindings=words.Where(i=>i.Op==71 && i.A[1]==33).ToDictionary(i=>i.A[0],i=>i.A[2]);
        var loads=words.Where(i=>i.Op==61).ToDictionary(i=>i.A[1],i=>i.A[2]);
        check(markedCalls.All(i=>i.A.Length==6 && rawAlpha.TryGetValue(i.A[4],out uint sample)
            && words.Any(w=>w.Op==88 && w.A[1]==sample && loads.TryGetValue(w.A[2],out uint root)
                && bindings.GetValueOrDefault(root)==5 && w.A[3]==i.A[5])),
            "every marker ray and occlusion sample share the exact native color tap UV, independently of u_hdr color alpha");
        check(words.Count(i=>i.Op==88 && loads.TryGetValue(i.A[2],out uint root) && bindings.GetValueOrDefault(root)==5)==7,
            "each native full-color tap receives its own unmasked depth sample including chromatic offsets");
        float[] hdr={.32f,.43f,.51f,1f};
        var hdrBlocked=CameraFilterChecks.Grade(shader,hdr,new[]{.5f,.5f},worldFrame:far,outputWidth:size,outputHeight:size,sceneDepthAlpha:.005f);
        var hdrVisible=CameraFilterChecks.Grade(shader,hdr,new[]{.5f,.5f},worldFrame:far,outputWidth:size,outputHeight:size,sceneDepthAlpha:.015f);
        check(hdrBlocked.SequenceEqual(hdr) && !hdrVisible.Take(3).SequenceEqual(hdr.Take(3)) && hdrVisible[3]==1,
            "CompositeHDR alpha fixed to one cannot force x-ray when independent u_ldr depth has a foreground wall");
        bool rejected=false;
        try{CameraSceneShader.Build(CameraFilterChecks.Source(),new(0,0,200,200),200,200,marker:target);}
        catch(InvalidOperationException){rejected=true;}
        check(rejected,"world geometry cannot silently fall back to a screen marker when native camera uniforms are absent");
        check(!CameraMotion.Default.HighlightTarget && !CameraMotion.Default.TargetSeeThrough
            && !new CameraMotion(HighlightTarget:true,TargetSeeThrough:true).Active,
            "highlight preference alone never starts a camera control");

        const int preview=120;byte[] pixels=new byte[preview*preview*3*4];
        byte[] previewShader=CameraSceneShader.Build(source,new(0,0,preview,preview),preview,preview,marker:target);
        var frames=new[]{Frame(new(0,0,8),Vector3.UnitZ),Frame(new(0,0,5),Vector3.UnitZ),Frame(new(1.4f,1,8.5f),new(-1.4f,-1,1.5f))};
        for(int panel=0;panel<3;panel++)for(int y=0;y<preview;y++)for(int x=0;x<preview;x++)
        {
            float gray=((x/15+y/15)%2==0)?.15f:.22f;
            var pixel=CameraFilterChecks.Grade(previewShader,new[]{gray,gray,gray,1f},new[]{(x+.5f)/preview,(y+.5f)/preview},
                outputWidth:preview,outputHeight:preview,worldFrame:frames[panel]);
            int at=(y*preview*3+panel*preview+x)*4;
            for(int c=0;c<3;c++)pixels[at+c]=(byte)Math.Clamp((int)MathF.Round(pixel[2-c]*255),0,255);
            pixels[at+3]=255;
        }
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(preview*3,preview,96,96,PixelFormats.Bgra32,null,pixels,preview*3*4)));
        using var file=File.Create(Path.Combine(output,"world-target-preview.png"));encoder.Save(file);
    }
}
