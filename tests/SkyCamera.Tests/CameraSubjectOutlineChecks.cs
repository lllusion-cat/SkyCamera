using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InfiniteEnergy.Camera;
using WpfApp1;

// Interpret the generated SPIR-V arithmetic against a synthetic stencil. GPU
// pipeline checks separately compile the actual 17 native composition sources.
internal static class CameraSubjectOutlineChecks
{
    private sealed record Ins(int Op,uint[] A);
    private static Ins[] Parse(byte[] bytes)
    {
        var result=new List<Ins>();
        for(int at=20;at<bytes.Length;){uint word=BitConverter.ToUInt32(bytes,at);int n=(int)(word>>16);
            var a=new uint[n-1];Buffer.BlockCopy(bytes,at+4,a,0,a.Length*4);result.Add(new((int)(word&65535),a));at+=n*4;}
        return result.ToArray();
    }
    private static byte[] Source()
    {
        var w=new List<uint>{0x07230203,0x00010500,0,40,0};
        void I(uint op,params uint[] a){w.Add(((uint)a.Length+1)<<16|op);w.AddRange(a);}
        I(11,12,0x4C534C47,0x6474732E,0x3035342E,0);I(71,13,34,1);
        I(22,1,32);I(21,2,32,0);I(20,3);I(23,4,1,2);I(23,5,1,3);I(23,6,2,4);
        I(25,7,2,1,0,0,0,1,0);I(27,8,7);I(32,9,0,8);I(32,10,7,4);I(32,11,7,5);
        I(59,9,13,0);I(59,10,14,7);I(59,11,15,7);I(54,1,20,0,1);I(248,30);
        I(61,5,21,15);I(62,15,21);I(61,4,22,14);I(62,14,22);
        I(61,8,23,13);I(61,4,25,14);I(87,6,24,23,25);I(253);I(56);
        return w.SelectMany(BitConverter.GetBytes).ToArray();
    }
    private sealed class Shader
    {
        private readonly Ins[] _body;
        private readonly Dictionary<uint,float[]> _constants=new();
        internal Shader(byte[] code)
        {
            var instructions=Parse(code);var uintTypes=instructions.Where(i=>i.Op==21).Select(i=>i.A[0]).ToHashSet();
            foreach(var i in instructions.Where(i=>i.Op==43))_constants[i.A[1]]=[uintTypes.Contains(i.A[0])?i.A[2]:BitConverter.UInt32BitsToSingle(i.A[2])];
            foreach(var i in instructions.Where(i=>i.Op==42))_constants[i.A[1]]=[0];
            foreach(var i in instructions.Where(i=>i.Op==44))_constants[i.A[1]]=i.A.Skip(2).Select(id=>_constants[id][0]).ToArray();
            _body=instructions.SkipWhile(i=>i.Op!=54).ToArray();
        }
        internal float[] Pixel(float x,float y,Func<float,float,bool> stencil)
        {
            var values=new Dictionary<uint,float[]>(_constants){[13]=[1],[14]=[x/1920,y/1008],[15]=[.2f,.4f,.6f]};
            float[] Binary(uint a,uint b,Func<float,float,float> f){var l=values[a];var r=values[b];return Enumerable.Range(0,Math.Max(l.Length,r.Length)).Select(i=>f(l[i%l.Length],r[i%r.Length])).ToArray();}
            foreach(var ins in _body){var a=ins.A;
                switch(ins.Op){
                    case 54:case 248:case 253:case 56:break;
                    case 61:values[a[1]]=values[a[2]];break;
                    case 62:values[a[0]]=values[a[1]];break;
                    case 80:values[a[1]]=a.Skip(2).SelectMany(id=>values[id]).ToArray();break;
                    case 81:values[a[1]]=[values[a[2]][a[3]]];break;
                    case 87:case 88:var uv=values[a[3]];values[a[1]]=[stencil(uv[0]*1920,uv[1]*1008)?128:0,0,0,0];break;
                    case 129:values[a[1]]=Binary(a[2],a[3],(x,y)=>x+y);break;
                    case 131:values[a[1]]=Binary(a[2],a[3],(x,y)=>x-y);break;
                    case 133:values[a[1]]=Binary(a[2],a[3],(x,y)=>x*y);break;
                    case 141:values[a[1]]=Binary(a[2],a[3],(x,y)=>x-y*MathF.Floor(x/y));break;
                    case 166:values[a[1]]=Binary(a[2],a[3],(x,y)=>x!=0||y!=0?1:0);break;
                    case 167:values[a[1]]=Binary(a[2],a[3],(x,y)=>x!=0&&y!=0?1:0);break;
                    case 168:values[a[1]]=values[a[2]].Select(x=>x==0?1f:0).ToArray();break;
                    case 169:var c=values[a[2]];var yes=values[a[3]];var no=values[a[4]];
                        values[a[1]]=Enumerable.Range(0,yes.Length).Select(i=>c[i%c.Length]!=0?yes[i]:no[i]).ToArray();break;
                    case 170:values[a[1]]=Binary(a[2],a[3],(x,y)=>x==y?1:0);break;
                    case 184:values[a[1]]=Binary(a[2],a[3],(x,y)=>x<y?1:0);break;
                    case 186:values[a[1]]=Binary(a[2],a[3],(x,y)=>x>y?1:0);break;
                    case 190:values[a[1]]=Binary(a[2],a[3],(x,y)=>x>=y?1:0);break;
                    case 12:values[a[1]]=values[a[4]].Select(x=>a[3] switch{4=>MathF.Abs(x),8=>MathF.Floor(x),13=>MathF.Sin(x),43=>Math.Clamp(x,values[a[5]][0],values[a[6]][0]),_=>throw new Exception("Unexpected outline GLSL op")}).ToArray();break;
                    default:throw new Exception("Unexpected outline opcode "+ins.Op);
                }
            }
            return values[15];
        }
    }
    internal static void Run(Action<bool,string> check,string output,bool render=false)
    {
        byte[] source=Source();float[] person=[.2f,.4f,.6f],green=[0,1,0],white=[1,1,1];
        bool Box(float x,float y)=>x>=700&&x<=900&&y>=300&&y<=700;
        bool Group(float x,float y)=>Box(x,y)||x>=1100&&x<=1300&&y>=300&&y<=700;
        foreach(var color in Enum.GetValues<CameraSubjectColor>())
        foreach(var style in Enum.GetValues<CameraSubjectOutline>()){
            byte[] code=CameraSubjectShader.Build(source,1920,1008,color,outline:style,empty:true);
            var empty=new Shader(code);float[] background=color==CameraSubjectColor.Green?green:color==CameraSubjectColor.Blue?[0,0,1]:white;
            check(empty.Pixel(800,500,(_,_)=>true).SequenceEqual(background)&&empty.Pixel(698,500,(_,_)=>true).SequenceEqual(background),
                "no visible owners keeps solid background without ghost people or outlines: "+color+" "+style);
            check(Parse(code).Count(i=>i.Op is 87 or 88)==1,"empty compositor adds no stencil sampling: "+color+" "+style);
        }
        foreach(var style in Enum.GetValues<CameraSubjectOutline>()){
            var shader=new Shader(CameraSubjectShader.Build(source,1920,1008,CameraSubjectColor.Green,outline:style));
            check(shader.Pixel(800,500,Box).SequenceEqual(person)&&shader.Pixel(700,500,Box).SequenceEqual(person),"outline never paints over the selected person's central mask: "+style);
            check(shader.Pixel(650,500,Box).SequenceEqual(green),"outline does not alter distant solid background: "+style);
            check(shader.Pixel(698,500,Group).SequenceEqual(shader.Pixel(1098,500,Group))||style==CameraSubjectOutline.Doodle,"outline uses the union mask for multiple selected people: "+style);
            check(shader.Pixel(698,500,Box).SequenceEqual(shader.Pixel(698,500,Box)),"stationary outline is deterministic without a frame clock: "+style);
            var high=new Shader(CameraSubjectShader.Build(source,3840,2016,CameraSubjectColor.Green,outline:style));
            check(high.Pixel(698,500,Box).SequenceEqual(shader.Pixel(698,500,Box)),"2x photos preserve proportional outline thickness: "+style);
            var mask=new Shader(CameraSubjectShader.Build(source,1920,1008,CameraSubjectColor.Green,maskOnly:true,outline:style));
            check(mask.Pixel(800,500,Box).SequenceEqual(white)&&mask.Pixel(698,500,Box).All(x=>x==0),"diagnostic mask remains binary with any outline preference: "+style);
        }
        Shader Make(CameraSubjectOutline style)=>new(CameraSubjectShader.Build(source,1920,1008,CameraSubjectColor.Green,outline:style));
        check(Make(CameraSubjectOutline.None).Pixel(698,500,Box).SequenceEqual(green),"no-outline is the unchanged baseline compositor");
        check(Make(CameraSubjectOutline.White).Pixel(697,500,Box).SequenceEqual(white),"solid white contour extends outside the silhouette");
        check(Make(CameraSubjectOutline.PixelSketch).Pixel(699,500,Box)[0]<.02f,"pixel sketch uses dark stepped exterior ink");
        var dashed=Make(CameraSubjectOutline.DashedWhite);var samples=Enumerable.Range(320,60).Select(y=>dashed.Pixel(698,y,Box)).ToArray();
        check(samples.Any(p=>p.SequenceEqual(white))&&samples.Any(p=>p.SequenceEqual(green)),"dashed white contour contains actual gaps along the silhouette");
        var doodle=Make(CameraSubjectOutline.Doodle);
        bool Lime(float[] p)=>p[0]>.85f&&p[1]==1&&p[2]<.25f;
        check(Enumerable.Range(686,14).Select(x=>doodle.Pixel(x,500,Box)).Any(Lime),"doodle draws the reference lime contour outside the person");
        check(doodle.Pixel(699,500,Box).SequenceEqual(green),"doodle leaves breathing room between the person and detached contour");
        check(Enumerable.Range(669,20).SelectMany(x=>Enumerable.Range(320,120).Select(y=>doodle.Pixel(x,y,Box))).Any(p=>p.SequenceEqual(white)),"doodle draws broad detached white pen strokes outside the lime line");
        var solid=Make(CameraSubjectOutline.White);
        check(Enumerable.Range(320,100).Select(y=>dashed.Pixel(695,y,Box)).Any(p=>p.SequenceEqual(white))
            &&Enumerable.Range(320,100).All(y=>solid.Pixel(695,y,Box).SequenceEqual(green)),"dashed contour is 6 pixels thick while the unchanged solid contour remains 4 pixels");
        check(doodle.Pixel(960,332,Box).SequenceEqual(white)&&doodle.Pixel(953,332,Box).SequenceEqual(white)
            &&doodle.Pixel(960,325,Box).SequenceEqual(white),"doodle places a complete white cross away from the silhouette");
        check(Enumerable.Range(943,35).SelectMany(x=>Enumerable.Range(438,40).Select(y=>doodle.Pixel(x,y,Box))).Any(Lime),"doodle draws outlined lime stars away from the silhouette");
        check(Make(CameraSubjectOutline.White).Pixel(0,500,(x,y)=>x<0).SequenceEqual(green),"neighbor stencil samples outside scene UV cannot wrap around the frame");
        bool invalid=false;try{CameraSubjectShader.Build(source,1920,1008,CameraSubjectColor.Green,outline:(CameraSubjectOutline)99);}catch(InvalidDataException){invalid=true;}
        check(invalid,"unknown outline styles are rejected before native publication");
        string path=Path.Combine(output,"outline-config.skyconfig");Directory.CreateDirectory(output);
        CameraConfigDocument.Create(new(){SubjectOutline=CameraSubjectOutline.Doodle,SubjectColor=CameraSubjectColor.Blue},"0.8.7").Write(path,"0.8.7");
        var config=CameraConfigDocument.Read(path,"0.8.7");
        check(config.SubjectOutline==CameraSubjectOutline.Doodle&&config.SubjectColor==CameraSubjectColor.Blue,"Config saves outline and background preferences without live player identities");
        check(config.Reset(CameraConfigArea.Display).SubjectOutline==CameraSubjectOutline.None&&config.Reset(CameraConfigArea.Motion).SubjectOutline==CameraSubjectOutline.Doodle,"display reset clears outline while unrelated regional reset preserves it");
        var old=JsonNode.Parse(File.ReadAllText(path));old["Preferences"].AsObject().Remove("SubjectOutline");old["Preferences"].AsObject().Remove("SubjectColor");File.WriteAllText(path,old.ToJsonString());
        check(CameraConfigDocument.Read(path,"0.8.7").SubjectOutline==CameraSubjectOutline.None,"old Config documents without outline fields remain readable");
        old["Preferences"]["SubjectOutline"]=99;File.WriteAllText(path,old.ToJsonString());invalid=false;
        try{CameraConfigDocument.Read(path,"0.8.7");}catch(InvalidDataException){invalid=true;}
        check(invalid,"Config rejects unknown outline values before restoring parameters");

        if(!render)return;
        // A small image made by executing the emitted arithmetic, not a separate
        // mock-up shader. Its exaggerated silhouettes exercise narrow limbs and
        // separated players; native GPU checks cover actual game source layouts.
        const int tile=240,height=256;var pixels=new byte[tile*5*height*3];
        bool Person(float x,float y){
            float cx=x<960?720:1200;
            return MathF.Pow((x-cx)/62,2)+MathF.Pow((y-275)/64,2)<1
                ||y>=340&&y<590&&MathF.Abs(x-cx)<38+(y-340)*.38f
                ||y>=590&&y<765&&(MathF.Abs(x-cx-36)<18||MathF.Abs(x-cx+36)<18);
        }
        foreach(var style in Enum.GetValues<CameraSubjectOutline>()){
            var shader=Make(style);
            for(int y=0;y<height;y++)for(int x=0;x<tile;x++){
                float sx=520+x*1.7f,sy=110+y*2.8f;
                var p=shader.Pixel(sx,sy,Person);int at=(y*tile*5+(int)style*tile+x)*3;
                for(int c=0;c<3;c++)pixels[at+c]=(byte)Math.Clamp((int)MathF.Round(p[c]*255),0,255);
            }
        }
        var bitmap=BitmapSource.Create(tile*5,height,96,96,PixelFormats.Rgb24,null,pixels,tile*5*3);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using var image=File.Create(Path.Combine(output,"subject-outline-synthetic.png"));png.Save(image);
    }
}
