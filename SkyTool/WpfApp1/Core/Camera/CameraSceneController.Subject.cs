using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

internal sealed partial class CameraSceneController
{
    private long SubjectSet(long[] originals,long fallback,long selection,CameraSubjectColor color,bool maskOnly=false,CameraSubjectOutline outline=CameraSubjectOutline.None,bool empty=false)
    {
        string setKey=$"subject:{fallback}:{(empty?0:selection)}:{color}:{maskOnly}:{(empty?CameraSubjectOutline.None:outline)}:{empty}";
        if(_sets.TryGetValue(setKey,out long existing))return existing;
        var configs=originals.Select(original=>{
            byte[] head=memory.Read(original,32);int length=BitConverter.ToInt32(head,12);
            if(length is <20 or >1048576)throw new InvalidDataException("人物合成着色器长度无效。");
            int program=BitConverter.ToInt32(head,8),w=BitConverter.ToInt32(head,16),h=BitConverter.ToInt32(head,20);
            long fragment=BitConverter.ToInt64(head);
            byte[] shader=CameraSubjectShader.Build(memory.Read(original+32,length),w,h,color,maskOnly,outline,empty);
            var key=(program,fragment,w,h,Convert.ToHexString(SHA256.HashData(shader)));
            if(_shaderConfigs.TryGetValue(key,out long found))return found;
            if(memory.Int32(State+100)>PipelineCapacity-_programs.Count)
                throw new CameraSceneCapacityException("人物合成缓存已达安全上限，保留已有画面；请关闭纯色背景后重试。");
            int bytes=(32+shader.Length+15)&~15;Reserve(bytes);long config=ConfigPage+_nextConfig;var blob=new byte[bytes];
            head.CopyTo(blob,0);BitConverter.GetBytes(shader.Length).CopyTo(blob,12);BitConverter.GetBytes(config).CopyTo(blob,24);shader.CopyTo(blob,32);
            memory.Write(config,blob);_nextConfig+=bytes;_shaderConfigs.Add(key,config);return config;
        }).ToArray();
        // The optional pointer is beyond the original 160-byte ABI, preserving
        // quality at +156 and every existing non-subject publication layout.
        long emptySet=empty?0:SubjectSet(originals,fallback,selection,color,maskOnly,outline,empty:true);
        byte[] table=new byte[empty?160:176];memory.Read(fallback,160).CopyTo(table,0);
        if(!empty)BitConverter.GetBytes(BitConverter.ToInt32(table,4)|0x60000000).CopyTo(table,4);
        for(int n=0;n<configs.Length;n++)BitConverter.GetBytes(configs[n]).CopyTo(table,8+n*8);
        BitConverter.GetBytes(fallback).CopyTo(table,136);
        // Leave offset 156 intact: the native shutter reads scene-resolution
        // quality here. Selection is an independent pointer at offset 144.
        BitConverter.GetBytes(selection).CopyTo(table,144);
        if(!empty)BitConverter.GetBytes(emptySet).CopyTo(table,160);
        Reserve(table.Length);long set=ConfigPage+_nextConfig;memory.Write(set,table);_nextConfig+=table.Length;_sets.Add(setKey,set);return set;
    }
    // Explicit diagnostic publication. Base ratio/grading remains available if
    // native owner/mask-frame checks fail; no all-green stale-frame fallback.
    internal void PreviewSubject(long context,long player,long selection,CameraSubjectColor color,bool maskOnly=false)
    {
        Install(context,player);
        if(context!=_context||player!=_player)throw new InvalidDataException("人物预览相机归属变化。");
        Require(memory.ModuleBase+BindSite,_bindJump);Require(memory.ModuleBase+CreateSite,_createCall);
        long window=memory.Pointer(context+0x90);float fw=memory.Float(window+0xBC0),fh=memory.Float(window+0xBC4);
        if(!float.IsFinite(fw)||!float.IsFinite(fh)||fw is <8 or >16384||fh is <8 or >16384)throw new InvalidDataException("人物预览尺寸无效。");
        int w=(int)fw,h=(int)fh;long pool=memory.Pointer(_backend+0xF48);
        var baseConfigs=_programs.Where(p=>IsDisplay(p.Value)).Select(p=>EnsureConfig(p.Key,p.Value,memory.Pointer(pool+p.Key*0x1A8L+0x88),w,h,
            CameraAspect.Native,0,CameraFilter.None,CameraProfessional.Default,CameraPhotoQuality.Default)).ToArray();
        long fallback=EnsureSet(baseConfigs);
        long[] configs=_programs.Where(p=>IsDisplay(p.Value)).Select(p=>{
            long fragment=memory.Pointer(pool+p.Key*0x1A8L+0x88);
            byte[] shader=CameraSubjectShader.Build(_sourceCode[p.Value],w,h,color,maskOnly);
            var key=(p.Key,fragment,w,h,Convert.ToHexString(SHA256.HashData(shader)));
            if(_shaderConfigs.TryGetValue(key,out long found))return found;
            int bytes=(32+shader.Length+15)&~15;Reserve(bytes);long config=ConfigPage+_nextConfig;var blob=new byte[bytes];
            BitConverter.GetBytes(fragment).CopyTo(blob,0);BitConverter.GetBytes(p.Key).CopyTo(blob,8);BitConverter.GetBytes(shader.Length).CopyTo(blob,12);
            BitConverter.GetBytes(w).CopyTo(blob,16);BitConverter.GetBytes(h).CopyTo(blob,20);BitConverter.GetBytes(config).CopyTo(blob,24);shader.CopyTo(blob,32);
            memory.Write(config,blob);_nextConfig+=bytes;_shaderConfigs.Add(key,config);return config;
        }).ToArray();
        string setKey=$"subject:{selection}:{w}:{h}:{color}:{maskOnly}";
        if(!_sets.TryGetValue(setKey,out long set)){
            Reserve(160);set=ConfigPage+_nextConfig;var blob=new byte[160];BitConverter.GetBytes(configs.Length).CopyTo(blob,0);BitConverter.GetBytes(0x40000000).CopyTo(blob,4);
            for(int n=0;n<configs.Length;n++)BitConverter.GetBytes(configs[n]).CopyTo(blob,8+n*8);
            BitConverter.GetBytes(fallback).CopyTo(blob,136);BitConverter.GetBytes(selection).CopyTo(blob,144);
            memory.Write(set,blob);_nextConfig+=160;_sets.Add(setKey,set);
        }
        memory.Write(State+80,BitConverter.GetBytes(set));memory.Write(State+48,BitConverter.GetBytes(Environment.TickCount64));memory.Write(State+56,BitConverter.GetBytes(1));
    }
}
