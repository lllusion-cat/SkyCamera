using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraFilterChecks
{
    private sealed record Instruction(int Op,uint[] A);
    // Reuse decoded instructions for image previews without holding on to the
    // thousands of short-lived shader variants used by the strength checks.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[],ShaderEvaluation> Evaluations=new();
    private sealed class ShaderEvaluation
    {
        internal readonly Dictionary<uint,float[]> Constants=new();
        internal readonly Instruction[] Body;
        internal readonly Dictionary<uint,int> Labels;
        internal readonly HashSet<uint> Uniforms;
        internal readonly uint[] Positions;
        internal readonly bool Spatial;
        internal ShaderEvaluation(byte[] shader)
        {
            var instructions=Parse(shader);
            var integerTypes=instructions.Where(i=>i.Op==21).Select(i=>i.A[0]).ToHashSet();
            foreach(var ins in instructions.Where(i=>i.Op==43))
                Constants[ins.A[1]]=new[]{integerTypes.Contains(ins.A[0])?(float)(int)ins.A[2]:BitConverter.UInt32BitsToSingle(ins.A[2])};
            foreach(var ins in instructions.Where(i=>i.Op==44))
                Constants[ins.A[1]]=ins.A.Skip(2).Select(id=>Constants[id][0]).ToArray();
            Body=instructions.Skip(instructions.FindLastIndex(i=>i.Op==54)+1).ToArray();
            Spatial=Body.Count(i=>i.Op==55)==3;
            Labels=Body.Select((instruction,index)=>(instruction,index)).Where(p=>p.instruction.Op==248).ToDictionary(p=>p.instruction.A[0],p=>p.index);
            Uniforms=instructions.Where(i=>i.Op==71&&i.A[1]==34&&i.A[2]==2).Select(i=>i.A[0]).ToHashSet();
            Positions=instructions.Where(i=>i.Op==71&&i.A[1]==11&&i.A[2]==15).Select(i=>i.A[0]).ToArray();
        }
    }
    private static List<Instruction> Parse(byte[] bytes)
    {
        var result=new List<Instruction>();
        for(int at=20;at<bytes.Length;)
        {
            uint word=BitConverter.ToUInt32(bytes,at);int count=(int)(word>>16);
            var args=new uint[count-1];Buffer.BlockCopy(bytes,at+4,args,0,args.Length*4);
            result.Add(new((int)(word&65535),args));at+=count*4;
        }
        return result;
    }
    // A minimal scene fixture contains seven full-size samples, one bloom and
    // one HUD sample. GPU compilation separately uses all nine verified game shaders.
    internal static byte[] Source(bool worldFrame = false)
    {
        var words=new List<uint>{0x07230203,0x00010500,0,64,0};
        void I(uint op,params uint[] a) {words.Add(((uint)a.Length+1)<<16|op);words.AddRange(a);}
        I(17,1);I(14,0,1);I(11,23,0x4C534C47,0x6474732E,0x3035342E,0); // GLSL.std.450
        I(15,4,18,0x6e69616d,0);
        foreach(var (variable,binding) in new[]{(9u,3u),(10u,5u),(11u,4u)}) {I(71,variable,34,1);I(71,variable,33,binding);}
        if(worldFrame)
        {
            I(71,47,34,1); I(71,47,33,2); I(71,44,2);
            foreach(var (member,offset) in new[]{(17u,608u),(34u,736u),(36u,768u),(38u,800u)}) I(72,44,member,35,offset);
        }
        I(22,1,32);I(23,2,1,2);I(23,3,1,4);I(20,4);I(21,5,32,1);
        I(25,6,1,1,0,0,0,1,0);I(27,7,6);I(32,8,0,7);
        I(59,8,9,0);I(59,8,10,0);I(59,8,11,0);
        if(worldFrame)
        {
            I(23,41,1,3); I(30,new[]{44u}.Concat(Enumerable.Repeat(41u,39)).ToArray());
            I(32,42,2,44); I(32,45,2,1); I(59,42,47,2);
        }
        I(43,1,12,0);I(43,1,13,0x3f000000);I(44,2,15,13,13);
        I(19,16);I(33,17,16);I(54,16,18,0,17);I(248,19);
        I(61,7,20,9);I(61,7,21,10);I(61,7,22,11);
        for(uint i=0;i<8;i++) I(87,3,32+i,i==7?21u:20u,15);
        I(87,3,40,22,15);I(253);I(56);
        return words.SelectMany(BitConverter.GetBytes).ToArray();
    }
    // Execute the generated arithmetic, rather than a copy of its implementation.
    internal static float[] Grade(byte[] shader,float[] color,float[] uv,
        Func<float,float,float[]> sample = null, int sceneWidth = 1920, int sceneHeight = 1008, int outputWidth = 1920, int outputHeight = 1008, float[][] worldFrame = null, float? sceneDepthAlpha = null, float[] sceneUv = null, CameraWorldLine[] worldLines = null)
    {
        var program=Evaluations.GetValue(shader,bytes=>new ShaderEvaluation(bytes));
        var values=new Dictionary<uint,float[]>(program.Constants);
        foreach(uint id in program.Positions)values[id]=new[]{uv[0]*outputWidth,uv[1]*outputHeight,0,1f};
        int parameter=0;bool spatial=program.Spatial;
        float[] Binary(uint a,uint b,Func<float,float,float> op)
        {
            var left=values[a];var right=values[b];
            return Enumerable.Range(0,Math.Max(left.Length,right.Length)).Select(i=>op(left[i%left.Length],right[i%right.Length])).ToArray();
        }
        var body=program.Body;var labels=program.Labels;var uniformIds=program.Uniforms;
        int steps=0; uint previousLabel=0,currentLabel=0;
        for(int ip=0;ip<body.Length;ip++)
        {
            if(++steps>100000)throw new Exception("shader test exceeded bounded execution budget");
            var ins=body[ip];
            var a=ins.A;
            switch(ins.Op)
            {
                case 55: values[a[1]]=parameter==0?color:worldFrame!=null&&parameter==1?new[]{sceneDepthAlpha??color[3]}:spatial&&parameter==1?new[]{1f}:sceneUv??uv;parameter++;break;
                case 248: currentLabel=a[0]; break;
                case 246: case 247: break;
                case 249: previousLabel=currentLabel;currentLabel=a[0];ip=labels[currentLabel];break;
                case 250: previousLabel=currentLabel;currentLabel=values[a[0]][0]!=0?a[1]:a[2];ip=labels[currentLabel];break;
                case 245:
                    int selected=Enumerable.Range(0,(a.Length-2)/2).Select(i=>2+i*2).Single(i=>a[i+1]==previousLabel);
                    values[a[1]]=values[a[selected]];break;
                case 59: values[a[1]]=new[]{0f};break;
                case 62: values[a[0]]=values[a[1]];break;
                case 61: case 100: case 111: case 110: values[a[1]]=values[a[2]];break;
                case 65:
                    int member=(int)values[a[3]][0],component=(int)values[a[^1]][0];
                    if(!uniformIds.Contains(a[2]))values[a[1]]=new[]{worldFrame[member][component]};
                    else if(member==0)values[a[1]]=new[]{0f};
                    else if(member==1)values[a[1]]=new[]{(float)(worldLines?.Length??0)};
                    else {
                        int element=(int)values[a[4]][0];var line=worldLines[element/2];var vector=element%2==0?line.A:line.B;
                        values[a[1]]=new[]{component switch{0=>vector.X,1=>vector.Y,2=>vector.Z,_=>line.Kind}};
                    }
                    break;
                case 103: values[a[1]]=new[]{(float)sceneWidth,sceneHeight};break;
                case 81: values[a[1]]=new[]{values[a[2]][a[3]]};break;
                case 129: values[a[1]]=Binary(a[2],a[3],(x,y)=>x+y);break;
                case 128: values[a[1]]=Binary(a[2],a[3],(x,y)=>x+y);break;
                case 132: values[a[1]]=Binary(a[2],a[3],(x,y)=>x*y);break;
                case 131: values[a[1]]=Binary(a[2],a[3],(x,y)=>x-y);break;
                case 133: case 142: values[a[1]]=Binary(a[2],a[3],(x,y)=>x*y);break;
                case 136: values[a[1]]=Binary(a[2],a[3],(x,y)=>x/y);break;
                case 167: values[a[1]]=Binary(a[2],a[3],(x,y)=>x!=0&&y!=0?1:0);break;
                case 166: values[a[1]]=Binary(a[2],a[3],(x,y)=>x!=0||y!=0?1:0);break;
                case 184: values[a[1]]=Binary(a[2],a[3],(x,y)=>x<y?1:0);break;
                case 177: values[a[1]]=Binary(a[2],a[3],(x,y)=>x<y?1:0);break;
                case 186: values[a[1]]=Binary(a[2],a[3],(x,y)=>x>y?1:0);break;
                case 180: values[a[1]]=Binary(a[2],a[3],(x,y)=>x==y?1:0);break;
                case 188: values[a[1]]=Binary(a[2],a[3],(x,y)=>x<=y?1:0);break;
                case 190: values[a[1]]=Binary(a[2],a[3],(x,y)=>x>=y?1:0);break;
                case 169: values[a[1]]=values[a[2]][0]!=0?values[a[3]]:values[a[4]];break;
                case 88:
                    var at=values[a[3]];values[a[1]]=sample?.Invoke(at[0],at[1])??color;break;
                case 12:
                    float x=values[a[4]][0];
                    values[a[1]]=new[]{a[3] switch {4=>MathF.Abs(x),8=>MathF.Floor(x),10=>x-MathF.Floor(x),13=>MathF.Sin(x),31=>MathF.Sqrt(x),32=>1/MathF.Sqrt(x),37=>MathF.Min(x,values[a[5]][0]),40=>MathF.Max(x,values[a[5]][0]),43=>Math.Clamp(x,values[a[5]][0],values[a[6]][0]),_=>throw new Exception("unknown filter intrinsic")}};break;
                case 80: values[a[1]]=a.Skip(2).Select(id=>values[id][0]).ToArray();break;
                case 254:return values[a[0]];
                default: throw new Exception("unknown filter arithmetic "+ins.Op);
            }
        }
        throw new Exception("filter return missing");
    }
    internal static void Run(Action<bool,string> check)
    {
        check(CameraFilters.Effective(CameraFilter.None,100)==0 && CameraFilters.Effective(CameraFilter.OldMovie,65)==65,
            "no-filter selection bypasses grading while old movie preserves selected strength");
        foreach(var (filter,strength) in new[]{(CameraFilter.OldMovie,-1),(CameraFilter.OldMovie,101),((CameraFilter)99,50)})
        {
            bool rejected=false;try{CameraFilters.Effective(filter,strength);}catch(ArgumentOutOfRangeException){rejected=true;}
            check(rejected,"invalid filter selection or strength is rejected before rendering");
        }
        byte[] source=Source();var crop=new CameraCrop(0,0,1920,1008);
        check(CameraSceneShader.Build(source,crop,1920,1008).SequenceEqual(CameraSceneShader.Build(source,crop,1920,1008,0)),
            "zero strength generates exactly the existing ungraded scene shader");
        var full=CameraSceneShader.Build(source,crop,1920,1008,100);var parsed=Parse(full);
        uint filterFunction=parsed.Last(i=>i.Op==54).A[1];
        check(parsed.Count(i=>i.Op==57 && i.A[2]==filterFunction)==7
            && parsed.Any(i=>i.Op==87 && i.A[1]==40 && i.A[2]==22),
            "old movie grades only full-resolution scene samples and leaves the HUD sample untouched");
        bool continuous=true,finite=true,alpha=true;
        foreach(var pixel in new[]{new[]{0f,0f,0f,.2f},new[]{.5f,.5f,.5f,.7f},new[]{.1f,.8f,.3f,1f},new[]{4f,2f,1f,.6f}})
        foreach(var uv in new[]{new[]{.5f,.5f},new[]{.02f,.02f},new[]{.9f,.6f}})
        {
            var maximum=Grade(full,pixel,uv);
            foreach(int strength in new[]{1,35,65,100})
            {
                var result=Grade(CameraSceneShader.Build(source,crop,1920,1008,strength),pixel,uv);
                for(int c=0;c<3;c++) continuous &= Math.Abs(result[c]-(pixel[c]+(maximum[c]-pixel[c])*strength/100f))<.00001f;
                finite &= result.All(float.IsFinite);alpha &= result[3]==pixel[3];
            }
        }
        check(continuous && finite && alpha,"generated SPIR-V interpolates continuous strength for black, color and HDR inputs while preserving alpha");
        var center=Grade(full,new[]{.5f,.5f,.5f,1f},new[]{.5f,.5f});
        var edge=Grade(full,new[]{.5f,.5f,.5f,1f},new[]{.02f,.02f});
        check(center[0]>center[1] && center[1]>center[2] && edge[0]<center[0] && edge[1]<center[1],
            "full-strength old movie produces warm sepia and darkened corners");
        check(center.SequenceEqual(Grade(full,new[]{.5f,.5f,.5f,1f},new[]{.5f,.5f})),
            "stationary film grain is deterministic instead of flashing between frames");
        var grades = new List<float[]>();
        foreach(var filter in Enum.GetValues<CameraFilter>().Where(f=>f!=CameraFilter.None))
        {
            byte[] ungraded = CameraSceneShader.Build(source,crop,1920,1008,0,filter);
            check(ungraded.SequenceEqual(CameraSceneShader.Build(source,crop,1920,1008,100,CameraFilter.None)),
                filter+" at zero and no-filter selection both preserve original grading");
            byte[] shader = CameraSceneShader.Build(source,crop,1920,1008,100,filter);
            var code=Parse(shader);uint fn=code.Last(i=>i.Op==54).A[1];
            check(code.Count(i=>i.Op==57&&i.A[2]==fn)==7
                &&code.Any(i=>i.Op==87&&i.A[1]==40&&i.A[2]==22),filter+" keeps HUD outside the filter");
            bool mixed=true,safe=true,stable=true;
            foreach(var pixel in new[]{new[]{0f,0f,0f,.2f},new[]{.5f,.5f,.5f,.7f},new[]{.1f,.8f,.3f,1f},new[]{4f,2f,1f,.6f}})
            foreach(var uv in new[]{new[]{.5f,.5f},new[]{.02f,.02f},new[]{.9f,.6f}})
            {
                var maximum=Grade(shader,pixel,uv);
                stable &= maximum.SequenceEqual(Grade(shader,pixel,uv));
                for(int level=1;level<=100;level++)
                {
                    var result=Grade(CameraSceneShader.Build(source,crop,1920,1008,level,filter),pixel,uv);
                    for(int c=0;c<3;c++)mixed &= Math.Abs(result[c]-(pixel[c]+(maximum[c]-pixel[c])*level/100f))<.00001f;
                    safe &= result.All(float.IsFinite)&&result.All(x=>x>=0)&&result[3]==pixel[3];
                }
            }
            check(mixed&&safe&&stable,filter+" supports every strength with finite HDR, preserved alpha and stable grain");
            if (!CameraFilters.IsSpecial(filter)) grades.Add(Grade(shader,new[]{.2f,.6f,.9f,1f},new[]{.5f,.5f}));
            check(!string.IsNullOrWhiteSpace(CameraFilters.Name(filter))&&!string.IsNullOrWhiteSpace(CameraFilters.Description(filter)),
                filter+" has a localized label and description");
        }
        check(grades.Select(g=>string.Join(",",g.Select(x=>MathF.Round(x,4)))).Distinct().Count()==Enum.GetValues<CameraFilter>().Count(f=>f!=CameraFilter.None&&!CameraFilters.IsSpecial(f)),
            "all color looks produce distinct outputs on a flat color; spatial effects are tested on scene detail");
        float[] Apply(CameraFilter filter,float[] pixel)=>Grade(CameraSceneShader.Build(source,crop,1920,1008,100,filter),pixel,new[]{.5f,.5f});
        var mono=Apply(CameraFilter.SilentFilm,new[]{.2f,.6f,.9f,1f});
        check(mono[0]==mono[1]&&mono[1]==mono[2],"silent film produces neutral monochrome without sepia tint");
        var pastel=Apply(CameraFilter.Macaron,new[]{.1f,.8f,.3f,1f});
        check(pastel.Take(3).Max()-pastel.Take(3).Min()<.7f&&pastel[0]>.1f,"macaron lifts shadows and softens color separation");
        var purple=Apply(CameraFilter.Blackcurrant,new[]{.5f,.5f,.5f,1f});
        check(purple[2]>purple[0]&&purple[0]>purple[1],"blackcurrant gives neutral colors a cool purple bias");
        var sweet=Apply(CameraFilter.Sweet,new[]{.5f,.5f,.5f,1f});
        check(sweet[0]>sweet[1]&&sweet[1]>sweet[2]&&sweet[1]>.5f,"sweet produces bright warm midtones");
        var filmShadows=Apply(CameraFilter.Cinematic,new[]{.03f,.03f,.03f,1f});
        var filmLight=Apply(CameraFilter.Cinematic,new[]{.8f,.8f,.8f,1f});
        check(filmShadows.Take(3).All(x=>x>0) && filmShadows[2]>filmShadows[0] && filmLight[0]>filmLight[2],
            "cinematic keeps shadow detail with cool shade and warm light instead of clipping dark tones");
        float FilmGray(float value)=>Apply(CameraFilter.Cinematic,new[]{value,value,value,1f})[1];
        var levels=new[]{0f,.001f,.01f,.03f,.1f,.3f,.6f,1f,2f,4f,8f,16f,64f}.Select(FilmGray).ToArray();
        check(levels.All(float.IsFinite) && levels.Zip(levels.Skip(1)).All(pair=>pair.Second>pair.First)
            && FilmGray(4)>1 && (FilmGray(4)-FilmGray(2))/2 < (FilmGray(.6f)-FilmGray(.3f))/.3f,
            "cinematic highlight shoulder retains ordered HDR highlights and smoothly reduces their slope");
        byte[] clearShader=CameraSceneShader.Build(source,crop,1920,1008,100,CameraFilter.Clear);
        var clearPixel=new[]{.4f,.4f,.4f,.7f};var clearUv=new[]{.5f,.5f};
        var clearFlat=Grade(clearShader,clearPixel,clearUv);
        var clearDetail=Grade(clearShader,clearPixel,clearUv,(u,v)=>u>.5f?new[]{.7f,.7f,.7f,.7f}:new[]{.1f,.1f,.1f,.7f});
        check(clearFlat[1]>.4f && clearDetail[1]>clearFlat[1] && clearDetail[3]==.7f,
            "clear look brightens neutral midtones and gently enhances local detail while preserving alpha");
        var clearCrop=CameraSceneShader.Build(source,CameraAspects.Crop(1920,1008,CameraAspect.Square),1920,1008,100,CameraFilter.Clear);
        var clearOutside=new[]{.02f,.5f};
        check(Grade(clearCrop,clearPixel,clearOutside).SequenceEqual(Grade(clearCrop,clearPixel,clearOutside,(u,v)=>new[]{8f,0,0,.7f})),
            "clear look never restores sharp source details outside the Gaussian crop");
        foreach(var filter in Enum.GetValues<CameraFilter>().Where(CameraFilters.IsArt))
        {
            byte[] shader=CameraSceneShader.Build(source,crop,1920,1008,100,filter);
            var pixel=new[]{.4f,.4f,.4f,.7f};var uv=new[]{.5f,.5f};
            var flat=Grade(shader,pixel,uv);
            var outlined=Grade(shader,pixel,uv,(u,v)=>u>.5f?new[]{1.8f,1.8f,1.8f,.7f}:new[]{.05f,.05f,.05f,.7f});
            check(outlined.Take(3).Sum()<flat.Take(3).Sum(),filter+" extracts a darker contour from neighboring scene pixels");
            var masked=CameraSceneShader.Build(source,CameraAspects.Crop(1920,1008,CameraAspect.Square),1920,1008,100,filter);
            var outside=new[]{.03f,.5f};
            check(Grade(masked,pixel,outside).SequenceEqual(Grade(masked,pixel,outside,(u,v)=>new[]{8f,0,0,.7f})),
                filter+" cannot reintroduce sharp source details outside the Gaussian crop");
            var coordinates=new List<(float U,float V)>();
            Grade(shader,pixel,uv,(u,v)=>{coordinates.Add((u,v));return pixel;},960,504);
            float spacing=filter==CameraFilter.Watercolor?2.5f:filter==CameraFilter.InkWash?2:1.25f;
            if(filter==CameraFilter.Cartoon)spacing=CameraSceneShader.CartoonSampleSpacing;
            check(coordinates.Count==(filter==CameraFilter.Cartoon?8:4)&&Math.Abs(coordinates.Max(p=>p.U)-.5f-spacing/960)<.000001f
                &&Math.Abs(coordinates.Max(p=>p.V)-.5f-spacing/504)<.000001f,
                filter+" samples the actual scene resolution under render scaling");
        }
        SpecialFilters(source, check);
        CartoonChecks(source,check);
    }

    private static void CartoonChecks(byte[] source,Action<bool,string> check)
    {
        check((int)CameraFilter.Cartoon==15&&CameraFilters.IsSpatial(CameraFilter.Cartoon)&&CameraFilters.IsArt(CameraFilter.Cartoon),
            "cartoon appends a spatial art filter without renumbering existing preferences");
        var shader=CameraSceneShader.Build(source,new CameraCrop(0,0,1920,1080),1920,1080,100,CameraFilter.Cartoon);
        var pixel=new[]{.3f,.32f,.35f,.4f};var uv=new[]{.5f,.5f};
        var flat=Grade(shader,pixel,uv,outputHeight:1080);
        var chromaEdge=Grade(shader,pixel,uv,(u,v)=>u>.5f?new[]{.8f,.1f,.15f,1f}:new[]{.05f,.32f,.2f,1f},outputHeight:1080);
        check(chromaEdge.Take(3).Sum()<flat.Take(3).Sum()&&chromaEdge[3]==pixel[3],"cartoon outlines color boundaries while preserving native alpha");
        var black=Grade(shader,new[]{0f,0f,0f,.7f},uv,outputHeight:1080);
        check(black[2]>black[1]&&black[1]>black[0]&&black[0]>0,"cartoon lifts dark faces into a restrained blue shadow instead of clipping black");
        var samples=new List<float>();
        for(int i=1;i<80;i++)
        {
            float value=i/100f;var input=new[]{value,value,value,1f};samples.Add(Grade(shader,input,uv,outputHeight:1080)[1]);
        }
        check(samples.Zip(samples.Skip(1)).Count(p=>p.Second-p.First<.002f)>20 && samples.Zip(samples.Skip(1)).All(p=>p.Second>=p.First-.00001f),
            "cartoon forms broad ordered shading bands with soft transitions");
        var taps=new List<(float U,float V)>();
        foreach(var corner in new[]{new[]{0f,0f},new[]{1f,0f},new[]{0f,1f},new[]{1f,1f}})
            Grade(shader,pixel,corner,(u,v)=>{taps.Add((u,v));return pixel;},sceneWidth:960,sceneHeight:540,outputHeight:1080);
        check(taps.Count==32&&taps.All(p=>p.U>=.5f/960&&p.U<=1-.5f/960&&p.V>=.5f/540&&p.V<=1-.5f/540),
            "cartoon keeps its eight-neighbor budget and clamps source texels at every edge");
        var noiseA=Grade(shader,pixel,new[]{.3f,.3f},outputHeight:1080);
        var noiseB=Grade(shader,pixel,new[]{.31f,.31f},outputHeight:1080);
        check(noiseA.SequenceEqual(noiseB),"cartoon flat colors have no paper grain or position-dependent flicker");
    }

    internal static int CartoonPreview(string input,string directory)
    {
        Directory.CreateDirectory(directory);
        var decoder=System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri(Path.GetFullPath(input)),System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var source=new System.Windows.Media.Imaging.FormatConvertedBitmap(decoder.Frames[0],System.Windows.Media.PixelFormats.Bgra32,null,0);
        int sw=source.PixelWidth,sh=source.PixelHeight,stride=sw*4;
        var inputPixels=new byte[stride*sh];source.CopyPixels(inputPixels,stride,0);
        float Linear(byte value){float x=value/255f;return x<=.04045f?x/12.92f:MathF.Pow((x+.055f)/1.055f,2.4f);}
        var linearPixels=new float[sw*sh*3];
        for(int i=0;i<sw*sh;i++)for(int c=0;c<3;c++)linearPixels[i*3+c]=Linear(inputPixels[i*4+2-c]);
        float[] Sample(float u,float v)
        {
            float x=Math.Clamp(u*sw-.5f,0,sw-1),y=Math.Clamp(v*sh-.5f,0,sh-1);
            int x0=(int)x,y0=(int)y,x1=Math.Min(x0+1,sw-1),y1=Math.Min(y0+1,sh-1);float tx=x-x0,ty=y-y0;
            var result=new float[4];result[3]=1;
            for(int c=0;c<3;c++)
            {
                float a=linearPixels[(y0*sw+x0)*3+c]*(1-tx)+linearPixels[(y0*sw+x1)*3+c]*tx;
                float b=linearPixels[(y1*sw+x0)*3+c]*(1-tx)+linearPixels[(y1*sw+x1)*3+c]*tx;
                result[c]=a*(1-ty)+b*ty;
            }
            return result;
        }
        // Native photo tonemapping is not available in this offline preview.
        // Decode/encode sRGB around the actual production filter arithmetic.
        const int width=480;int height=(int)Math.Round(width*(double)sh/sw);
        foreach(int strength in new[]{0,80,100})
        {
            var shader=strength==0?null:CameraSceneShader.Build(Source(),new CameraCrop(0,0,sw,sh),sw,sh,strength,CameraFilter.Cartoon);
            var output=new byte[width*height*4];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                var uv=new[]{(x+.5f)/width,(y+.5f)/height};var native=Sample(uv[0],uv[1]);
                var color=shader==null?native:Grade(shader,native,uv,Sample,sw,sh,sw,sh);int at=(y*width+x)*4;
                for(int c=0;c<3;c++)
                {
                    float linear=Math.Clamp(color[2-c],0,1),encoded=linear<=.0031308f?linear*12.92f:1.055f*MathF.Pow(linear,1/2.4f)-.055f;
                    output[at+c]=(byte)Math.Clamp((int)MathF.Round(encoded*255),0,255);
                }
                output[at+3]=255;
            }
            var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(width,height,96,96,System.Windows.Media.PixelFormats.Bgra32,null,output,width*4);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var stream=File.Create(Path.Combine(directory,"cartoon-"+strength+".png")))encoder.Save(stream);
            Console.WriteLine("Saved screenshot preview at "+strength+"%");
        }
        return 0;
    }

    private static void SpecialFilters(byte[] source, Action<bool,string> check)
    {
        check((int)CameraFilter.Clear==12 && (int)CameraFilter.Impact==13 && (int)CameraFilter.FishEye==14,
            "special filters append persisted IDs without changing existing shot and preference IDs");
        float[] Scene(float u,float v)=>new[]{u*u*4,v*v*3,u*v*2,.33f};
        foreach(var filter in new[]{CameraFilter.Impact,CameraFilter.FishEye})
        foreach(var (width,height) in new[]{(1920,1080),(1080,1920),(1024,1024)})
        foreach(var aspect in new[]{CameraAspect.Native,CameraAspect.Square,CameraAspect.NineSixteen})
        {
            var crop=CameraAspects.Crop(width,height,aspect);
            byte[] Build(int strength)=>CameraSceneShader.Build(source,crop,width,height,strength,filter);
            float cx=(crop.X+crop.Width*.5f)/width,cy=(crop.Y+crop.Height*.5f)/height;
            var at=new[]{cx+crop.Width*.35f/width,cy+crop.Height*.2f/height};var pixel=Scene(at[0],at[1]);pixel[3]=.7f;
            var center=Scene(cx,cy);center[3]=.7f;
            var middle=Grade(Build(100),center,new[]{cx,cy},Scene,outputWidth:width,outputHeight:height);
            check(middle.Zip(center).All(p=>Math.Abs(p.First-p.Second)<.000002f),filter+" preserves the focus center: "+width+"x"+height+" "+aspect);
            var taps=new List<(float U,float V)>();
            var full=Grade(Build(100),pixel,at,(u,v)=>{taps.Add((u,v));return Scene(u,v);},sceneWidth:width/2,sceneHeight:height/2,outputWidth:width,outputHeight:height);
            check(taps.Count==(filter==CameraFilter.Impact?12:1) && taps.All(p=>p.U>=cx&&p.U<=at[0]&&p.V>=cy&&p.V<=at[1])
                && full.All(float.IsFinite)&&full[3]==.7f && full[0]<pixel[0] && full[1]<pixel[1],
                filter+" samples scene detail inward with bounded cost and original alpha: "+aspect);
            var weak=Grade(Build(25),pixel,at,Scene,outputWidth:width,outputHeight:height);
            check(weak[0]>full[0]&&weak[0]<pixel[0],filter+" strength continuously increases the spatial effect: "+aspect);
            if(filter==CameraFilter.FishEye)
            {
                var expected=Scene(taps[0].U,taps[0].V);
                check(full.Take(3).SequenceEqual(expected.Take(3)),"fisheye returns one warped image without cross-fading an unwarped ghost");
            }
            if(aspect!=CameraAspect.Native && (crop.X>0||crop.Y>0))
            {
                var outside=crop.X>0?new[]{.001f,cy}:new[]{cx,.001f};int reads=0;
                var masked=Grade(Build(100),pixel,outside,(u,v)=>{reads++;return new[]{8f,0,0,1f};},outputWidth:width,outputHeight:height);
                check(reads==0&&masked.SequenceEqual(pixel),filter+" preserves the blurred crop without recovering sharp source pixels");
            }
        }
        foreach(var filter in new[]{CameraFilter.Impact,CameraFilter.FishEye})
        {
            var shader=CameraSceneShader.Build(source,new CameraCrop(0,0,1920,1080),1920,1080,100,filter);
            var coordinates=new List<(float U,float V)>();
            foreach(var at in new[]{new[]{0f,0f},new[]{1f,1f},new[]{1f,0f},new[]{0f,1f}})
                Grade(shader,Scene(at[0],at[1]),at,(u,v)=>{coordinates.Add((u,v));return Scene(u,v);},sceneWidth:960,sceneHeight:540,outputHeight:1080);
            check(coordinates.All(p=>p.U>=.5f/960&&p.U<=1-.5f/960&&p.V>=.5f/540&&p.V<=1-.5f/540),
                filter+" clamps all taps to actual scene half texels at screen edges and render scaling");
        }
        var lensShader=CameraSceneShader.Build(source,new CameraCrop(0,0,1920,1080),1920,1080,100,CameraFilter.FishEye);
        var horizontal=Grade(lensShader,Scene(.6f,.5f),new[]{.6f,.5f},Scene,outputHeight:1080);
        var vertical=Grade(lensShader,Scene(.5f,.5f+192f/1080),new[]{.5f,.5f+192f/1080},Scene,outputHeight:1080);
        float horizontalScale=(MathF.Sqrt(horizontal[0]/4)-.5f)/.1f;
        float verticalScale=(MathF.Sqrt(vertical[1]/3)-.5f)/(192f/1080);
        check(Math.Abs(horizontalScale-verticalScale)<.000002f,"fisheye uses equal radial distortion at equal horizontal and vertical pixel distances");
    }

    // Offline visual reference executed from the production SPIR-V arithmetic.
    // This synthetic chart does not claim real-game rendering verification.
    internal static int Preview(string directory)
    {
        Directory.CreateDirectory(directory);
        const int width=240,height=144;
        float[] Chart(float u,float v)
        {
            float x=u*width,y=v*height;
            bool grid=x%24<1.4f||y%24<1.4f;
            bool circle=(x-width*.5f)*(x-width*.5f)+(y-height*.5f)*(y-height*.5f)<14*14;
            if(circle)return new[]{.95f,.68f,.18f,1f};
            if(grid)return new[]{.75f,.9f,1f,1f};
            return new[]{.08f+u*.15f,.10f+v*.18f,.22f+u*v*.16f,1f};
        }
        foreach(var filter in new[]{CameraFilter.None,CameraFilter.Impact,CameraFilter.FishEye})
        {
            byte[] shader=filter==CameraFilter.None?null:CameraSceneShader.Build(Source(),new CameraCrop(0,0,width,height),width,height,100,filter);
            var pixels=new byte[width*height*4];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                var uv=new[]{(x+.5f)/width,(y+.5f)/height};var native=Chart(uv[0],uv[1]);
                var color=shader==null?native:Grade(shader,native,uv,Chart,width,height,width,height);
                int at=(y*width+x)*4;
                for(int c=0;c<3;c++)pixels[at+c]=(byte)Math.Clamp((int)MathF.Round(color[2-c]*255),0,255);
                pixels[at+3]=255;
            }
            var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(width,height,96,96,System.Windows.Media.PixelFormats.Bgra32,null,pixels,width*4);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream=File.Create(Path.Combine(directory,filter+".png"));encoder.Save(stream);
        }
        Console.WriteLine("Three synthetic special-filter previews saved");return 0;
    }
}
