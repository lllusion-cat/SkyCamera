using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;
internal enum CameraSubjectColor { Green,Blue,White }
internal enum CameraSubjectOutline { None,PixelSketch,White,DashedWhite,Doodle }

// Composite before native UI blending using the native stencil's scene UV.
// Output FragCoord is not the scene ray after the game's lens transform.
internal static class CameraSubjectShader
{
    private sealed record Ins(int Op,uint[] A);
    internal static byte[] Build(byte[] source,int width,int height,CameraSubjectColor color,bool maskOnly=false,CameraSubjectOutline outline=CameraSubjectOutline.None,bool empty=false)
    {
        if(width is <8 or >16384||height is <8 or >16384||!Enum.IsDefined(color)||!Enum.IsDefined(outline)
            ||source.Length<20||source.Length%4!=0)throw new InvalidDataException("人物纯色合成参数无效。");
        uint[] header=new uint[5];Buffer.BlockCopy(source,0,header,0,20);
        if(header[0]!=0x07230203||header[1]!=0x00010500||header[3]>100000)throw new InvalidDataException("人物合成着色器版本无效。");
        var input=new List<Ins>();
        for(int at=20;at<source.Length;){
            uint word=BitConverter.ToUInt32(source,at);int count=(int)(word>>16);
            if(count<1||count>(source.Length-at)/4)throw new InvalidDataException("人物合成着色器损坏。");
            uint[] args=new uint[count-1];Buffer.BlockCopy(source,at+4,args,0,args.Length*4);input.Add(new((int)(word&65535),args));at+=count*4;
        }
        uint next=header[3];uint Id()=>next++;
        var declarations=new List<Ins>();
        void D(int op,params uint[] a)=>declarations.Add(new(op,a));
        uint Type(int op,params uint[] shape)=>input.Single(i=>i.Op==op&&i.A.Skip(1).SequenceEqual(shape)).A[0];
        uint f32=Type(22,32),u32=Type(21,32,0),boolean=Type(20),v2=Type(23,f32,2),v3=Type(23,f32,3);
        uint image=Type(25,u32,1,0,0,0,1,0),sampled=Type(27,image),u4=Type(23,u32,4);
        var pointers=input.Where(i=>i.Op==32).ToDictionary(i=>i.A[0],i=>i.A[2]);
        var sets=input.Where(i=>i.Op==71&&i.A[1]==34).ToDictionary(i=>i.A[0],i=>i.A[2]);
        uint texture=input.Single(i=>i.Op==59&&i.A[2]==0&&pointers.GetValueOrDefault(i.A[0])==sampled&&sets.GetValueOrDefault(i.A[1])==1).A[1];
        var loads=input.Where(i=>i.Op==61).ToDictionary(i=>i.A[1],i=>i);
        var maskRead=input.Single(i=>(i.Op is 87 or 88)&&i.A[0]==u4&&loads.TryGetValue(i.A[2],out var l)&&l.A[2]==texture);
        if(!loads.TryGetValue(maskRead.A[3],out var uvLoad)||uvLoad.A[0]!=v2)throw new InvalidDataException("原生人物遮罩坐标布局不匹配。");
        int atUv=input.FindIndex(i=>i.Op==62&&i.A[0]==uvLoad.A[2]);
        if(atUv<3||input[atUv-1].Op!=61||input[atUv-1].A[0]!=v2||input[atUv-1].A[1]!=input[atUv].A[1]
            ||input[atUv-2].Op!=62||input[atUv-3].Op!=61||input[atUv-3].A[0]!=v3
            ||input[atUv-3].A[1]!=input[atUv-2].A[1])throw new InvalidDataException("原生场景与 UI 合成边界不匹配。");
        uint scene=input[atUv-2].A[0],uv=input[atUv].A[1];
        if(!input.Any(i=>i.Op==59&&i.A[1]==scene&&pointers.GetValueOrDefault(i.A[0])==v3))throw new InvalidDataException("原生场景颜色布局不匹配。");
        uint Constant(float value){uint id=Id();D(43,f32,id,unchecked((uint)BitConverter.SingleToInt32Bits(value)));return id;}
        uint zero=Constant(0),one=Constant(1),bg=Id(),white=Id(),wanted=Id();
        uint red=color==CameraSubjectColor.White?one:zero,green=color!=CameraSubjectColor.Blue?one:zero,blue=color!=CameraSubjectColor.Green?one:zero;
        if(maskOnly)red=green=blue=zero;
        D(44,v3,bg,red,green,blue);D(44,v3,white,one,one,one);D(43,u32,wanted,128);
        uint bool3=input.FirstOrDefault(i=>i.Op==23&&i.A.Skip(1).SequenceEqual(new[]{boolean,3u}))?.A[0]??0;
        if(bool3==0){bool3=Id();D(23,bool3,boolean,3);}
        var composed=new List<Ins>();void F(int op,params uint[] a)=>composed.Add(new(op,a));
        uint tex=Id(),mask=Id(),value=Id(),match=Id(),conditions=Id(),original=Id(),result=Id();
        if(empty)D(42,boolean,match); // OpConstantFalse: never reuse old mask pixels.
        else{F(61,sampled,tex,texture);F(88,u4,mask,tex,uv,2,zero);F(81,u32,value,mask,0);F(170,boolean,match,value,wanted);}
        uint background=bg;
        if(!empty&&!maskOnly&&outline!=CameraSubjectOutline.None){
            uint glsl=input.Single(i=>i.Op==11&&System.Text.Encoding.ASCII.GetString(
                i.A.Skip(1).SelectMany(BitConverter.GetBytes).ToArray()).TrimEnd('\0')=="GLSL.std.450").A[0];
            uint Op(int op,uint type,params uint[] args){uint id=Id();F(op,new[]{type,id}.Concat(args).ToArray());return id;}
            uint Add(uint a,uint b)=>Op(129,f32,a,b);
            uint Sub(uint a,uint b)=>Op(131,f32,a,b);
            uint Mul(uint a,float b)=>Op(133,f32,a,Constant(b));
            uint Ext(uint op,params uint[] args)=>Op(12,f32,new[]{glsl,op}.Concat(args).ToArray());
            uint Both(uint a,uint b)=>Op(167,boolean,a,b);
            uint Either(uint a,uint b)=>Op(166,boolean,a,b);
            uint Color(float r,float g,float b){uint id=Id();D(44,v3,id,Constant(r),Constant(g),Constant(b));return id;}
            uint Paint(uint when,uint ink,uint underneath){uint predicate=Op(80,bool3,when,when,when);return Op(169,v3,predicate,ink,underneath);}
            uint u=Op(81,f32,uv,0),v=Op(81,f32,uv,1);
            // Thickness is defined at 1008 lines, scaling with a high-resolution
            // native photo. Sample the SAME lens-transformed scene UV as stencil;
            // output FragCoord would outline another location under lens blur.
            float referenceWidth=width*1008f/height;
            uint px=Mul(u,referenceWidth),py=Mul(v,1008);
            uint sampleU=u,sampleV=v;
            if(outline==CameraSubjectOutline.PixelSketch){
                sampleU=Mul(Add(Mul(Ext(8,Mul(px,.5f)),2),one),1/referenceWidth);
                sampleV=Mul(Add(Mul(Ext(8,Mul(py,.5f)),2),one),1/1008f);
            }
            uint Hit(uint x,uint y){
                uint at=Op(80,v2,x,y),tap=Op(88,u4,tex,at,2,zero),label=Op(81,u32,tap,0);
                uint inside=Both(Both(Op(190,boolean,x,zero),Op(184,boolean,x,one)),
                    Both(Op(190,boolean,y,zero),Op(184,boolean,y,one)));
                return Both(inside,Op(170,boolean,label,wanted));
            }
            uint Tap(float dx,float dy,uint radius)=>Hit(Add(sampleU,Mul(radius,dx/referenceWidth)),Add(sampleV,Mul(radius,dy/1008f)));
            uint Ring(uint radius){
                uint hit=Tap(1,0,radius);
                foreach(var (dx,dy) in new[]{(-1f,0f),(0f,1f),(0f,-1f),(.7071f,.7071f),(-.7071f,.7071f),(.7071f,-.7071f),(-.7071f,-.7071f)})
                    hit=Either(hit,Tap(dx,dy,radius));
                return hit;
            }
            uint Dilate(uint radius)=>Either(Ring(Mul(radius,.5f)),Ring(radius));
            // Dashed ink is 50% wider than the solid contour, with a slightly
            // longer cadence so the heavier strokes still have visible gaps.
            uint radius=Constant(outline==CameraSubjectOutline.PixelSketch?2:outline==CameraSubjectOutline.DashedWhite?6:4);
            uint edge=outline==CameraSubjectOutline.Doodle?match:Dilate(radius),ink=outline==CameraSubjectOutline.PixelSketch?Color(.012f,.012f,.018f):white;
            if(outline==CameraSubjectOutline.DashedWhite){
                uint Bit(uint hit)=>Op(169,f32,hit,one,zero);
                uint gx=Ext(4,Sub(Bit(Tap(1,0,radius)),Bit(Tap(-1,0,radius))));
                uint gy=Ext(4,Sub(Bit(Tap(0,1,radius)),Bit(Tap(0,-1,radius))));
                uint along=Op(169,f32,Op(186,boolean,gx,gy),py,px);
                uint phase=Op(141,f32,along,Constant(26));
                edge=Both(edge,Op(184,boolean,phase,Constant(17)));
            }
            if(outline==CameraSubjectOutline.Doodle){
                uint Not(uint a)=>Op(168,boolean,a);
                uint Less(uint a,float b)=>Op(184,boolean,a,Constant(b));
                uint Mod(uint a,float b)=>Op(141,f32,a,Constant(b));
                uint lime=Color(.90f,1,.20f);
                // Reference: detached lime contour + broad, broken white pen
                // strokes, rather than a solid white rim with random RGB noise.
                // Fixed spatial waves have no animation clock or frame seed.
                uint wave=Ext(13,Add(Mul(px,.055f),Mul(Ext(13,Mul(py,.061f)),1.2f)));
                uint near=Add(Constant(8),Mul(wave,1.1f));
                uint nearInner=Ring(Sub(near,Constant(2.5f)));
                edge=Both(Ring(near),Not(nearInner));ink=lime;
                uint outer=Ring(Add(near,Constant(16))),inner=Ring(Add(near,Constant(10)));
                uint phase=Mod(Add(Add(Mul(px,.47f),Mul(py,.79f)),Mul(Ext(13,Mul(py,.027f)),8)),100);
                uint pen=Both(Both(outer,Not(inner)),Less(phase,68));
                background=Paint(pen,white,bg);

                // Sparse hand-drawn symbols. Decide eligibility at each cell's
                // center, so the ENTIRE star/cross survives instead of clipping
                // a glyph against a varying per-pixel distance-to-mask band.
                uint cellX=Ext(8,Mul(px,1/128f)),cellY=Ext(8,Mul(py,1/128f));
                uint variant=Mod(Add(cellX,Mul(cellY,3)),4);
                uint centerX=Add(Mul(cellX,128),Constant(64));
                uint centerY=Add(Add(Mul(cellY,128),Constant(64)),Mul(Ext(13,Mul(cellX,2)),12));
                uint cu=Mul(centerX,1/referenceWidth),cv=Mul(centerY,1/1008f);
                uint Around(float r){
                    uint hit=Hit(Add(cu,Constant(r/referenceWidth)),cv);
                    foreach(var (dx,dy) in new[]{(-1f,0f),(0f,1f),(0f,-1f),(.7071f,.7071f),(-.7071f,.7071f),(.7071f,-.7071f),(-.7071f,-.7071f)})
                        hit=Either(hit,Hit(Add(cu,Constant(dx*r/referenceWidth)),Add(cv,Constant(dy*r/1008f))));
                    return hit;
                }
                uint eligible=Both(Either(Around(52),Around(76)),Not(Either(Around(28),Hit(cu,cv))));
                uint dx=Sub(px,centerX),dy=Sub(py,centerY);
                // Slight rotation is different for each cell, still deterministic.
                uint tilt=Mul(Sub(variant,Constant(1.5f)),.12f);
                uint gx=Add(dx,Op(133,f32,dy,tilt)),gy=Sub(dy,Op(133,f32,dx,tilt));
                uint Segment(float ax,float ay,float bx,float by,float thickness){
                    float sx=bx-ax,sy=by-ay,len=sx*sx+sy*sy;
                    uint x=Sub(gx,Constant(ax)),y=Sub(gy,Constant(ay));
                    uint t=Ext(43,Mul(Add(Mul(x,sx),Mul(y,sy)),1/len),zero,one);
                    uint ex=Sub(x,Mul(t,sx)),ey=Sub(y,Mul(t,sy));
                    return Less(Add(Op(133,f32,ex,ex),Op(133,f32,ey,ey)),thickness*thickness);
                }
                uint star=zero;
                for(int i=0;i<10;i++){
                    float a=-MathF.PI/2+i*MathF.PI/5,b=-MathF.PI/2+(i+1)*MathF.PI/5;
                    float ra=i%2==0?15:7,rb=i%2==0?7:15;
                    uint line=Segment(MathF.Cos(a)*ra,MathF.Sin(a)*ra,MathF.Cos(b)*rb,MathF.Sin(b)*rb,1.7f);
                    star=i==0?line:Either(star,line);
                }
                uint cross=Either(Segment(-9,0,9,0,3),Segment(0,-9,0,9,3));
                uint rays=Either(Segment(-10,5,-5,-5,2.3f),Either(Segment(0,3,3,-10,2.3f),Segment(9,6,15,-3,2.3f)));
                uint arrow=Either(Segment(-12,-10,11,0,2),Either(Segment(11,0,-9,11,2),Segment(-9,11,-12,-10,2)));
                uint symbol=Either(Both(Less(variant,.5f),star),Either(Both(Both(Op(190,boolean,variant,Constant(.5f)),Less(variant,1.5f)),cross),
                    Either(Both(Both(Op(190,boolean,variant,Constant(1.5f)),Less(variant,2.5f)),rays),Both(Op(190,boolean,variant,Constant(2.5f)),arrow))));
                background=Paint(Both(eligible,symbol),Paint(Either(Less(variant,.5f),Op(190,boolean,variant,Constant(2.5f))),lime,white),background);
            }
            background=Paint(edge,ink,background);
        }
        // Always preserve the exact central mask, including small limbs. Only
        // exterior background pixels receive ink, before native HUD blending.
        F(80,bool3,conditions,match,match,match);F(61,v3,original,scene);F(169,v3,result,conditions,maskOnly?white:original,background);F(62,scene,result);
        input.InsertRange(atUv+1,composed);input.InsertRange(input.FindIndex(i=>i.Op==54),declarations);
        header[3]=next;using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        foreach(uint word in header)writer.Write(word);
        foreach(var ins in input){writer.Write((uint)((ins.A.Length+1)<<16)|(uint)ins.Op);foreach(uint word in ins.A)writer.Write(word);}
        return stream.ToArray();
    }
}
