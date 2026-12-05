using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraFilterChecks
{
    private sealed record Instruction(int Op,uint[] A);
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
        var instructions=Parse(shader);var values=new Dictionary<uint,float[]>();
        foreach(var ins in instructions.Where(i=>i.Op==43)) values[ins.A[1]]=new[]{BitConverter.UInt32BitsToSingle(ins.A[2])};
        var integerTypes=instructions.Where(i=>i.Op==21).Select(i=>i.A[0]).ToHashSet();
        var integers=instructions.Where(i=>i.Op==43 && integerTypes.Contains(i.A[0])).ToDictionary(i=>i.A[1],i=>(int)i.A[2]);
        foreach(var pair in integers)values[pair.Key]=new[]{(float)pair.Value};
        foreach(var ins in instructions.Where(i=>i.Op==44)) values[ins.A[1]]=ins.A.Skip(2).Select(id=>values[id][0]).ToArray();
        foreach(var ins in instructions.Where(i=>i.Op==71&&i.A[1]==11&&i.A[2]==15))
            values[ins.A[0]]=new[]{uv[0]*outputWidth,uv[1]*outputHeight,0,1f};
        int start=instructions.FindLastIndex(i=>i.Op==54),parameter=0;
        bool spatial=instructions.Skip(start+1).Count(i=>i.Op==55)==3;
        float[] Binary(uint a,uint b,Func<float,float,float> op)
        {
            var left=values[a];var right=values[b];
            return Enumerable.Range(0,Math.Max(left.Length,right.Length)).Select(i=>op(left[i%left.Length],right[i%right.Length])).ToArray();
        }
        var body=instructions.Skip(start+1).ToArray();
        var labels=body.Select((instruction,index)=>(instruction,index)).Where(p=>p.instruction.Op==248).ToDictionary(p=>p.instruction.A[0],p=>p.index);
        var uniformIds=instructions.Where(i=>i.Op==71&&i.A[1]==34&&i.A[2]==2).Select(i=>i.A[0]).ToHashSet();
        int steps=0;
        for(int ip=0;ip<body.Length;ip++)
        {
            if(++steps>100000)throw new Exception("shader test exceeded bounded execution budget");
            var ins=body[ip];
            var a=ins.A;
            switch(ins.Op)
            {
                case 55: values[a[1]]=parameter==0?color:worldFrame!=null&&parameter==1?new[]{sceneDepthAlpha??color[3]}:spatial&&parameter==1?new[]{1f}:sceneUv??uv;parameter++;break;
                case 248: case 246: case 247: break;
                case 249: ip=labels[a[0]];break;
                case 250: ip=labels[values[a[0]][0]!=0?a[1]:a[2]];break;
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
            grades.Add(Grade(shader,new[]{.2f,.6f,.9f,1f},new[]{.5f,.5f}));
            check(!string.IsNullOrWhiteSpace(CameraFilters.Name(filter))&&!string.IsNullOrWhiteSpace(CameraFilters.Description(filter)),
                filter+" has a localized label and description");
        }
        check(grades.Select(g=>string.Join(",",g.Select(x=>MathF.Round(x,4)))).Distinct().Count()==Enum.GetValues<CameraFilter>().Length-1,
            "all looks produce distinct outputs");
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
            check(coordinates.Count==4&&Math.Abs(coordinates.Max(p=>p.U)-.5f-spacing/960)<.000001f
                &&Math.Abs(coordinates.Max(p=>p.V)-.5f-spacing/504)<.000001f,
                filter+" samples the actual scene resolution under render scaling");
        }
    }
}
