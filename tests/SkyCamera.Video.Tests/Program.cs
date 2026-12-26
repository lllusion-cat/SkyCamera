using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Sky.Camera.Video;

int checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void Reject(Action action, string name) { bool rejected=false; try{action();}catch(ArgumentException){rejected=true;} Check(rejected,name); }
new VideoOptions().Validate();
Check(new VideoOptions().RifeTileSize==512 && new VideoOptions().InterpolationFactor==2,"default 512 core and 2x interpolation");
Reject(()=>new VideoOptions{InterpolationFactor=1}.Validate(),"interpolation bypass rejected");
Reject(()=>new VideoOptions{RifeTileSize=257}.Validate(),"unaligned tiles rejected");
Check(DirectMlDevice.Select([new(2,"integrated",0x8086,128_000_000,false),new(5,"discrete",0x10de,4_000_000_000,false)])==5,"discrete GPU selected");
Check(VideoTileGrid.Count(1920,1080,512,512)==12 && VideoTileGrid.Count(3840,2160,512,512)==40,"native 1080p and 4K block counts");
foreach(var (w,h) in new[]{(67,65),(1920,1080),(3840,2160)}){
    var geometry=VideoGeometry.Plan(w,h,new());
    Check(geometry.Width==w && geometry.Height==h,"native geometry unchanged including odd dimensions");
    var tiles=VideoTileGrid.Plan(w,h,512,512).ToArray();
    Check(tiles.Sum(t=>(long)t.Width*t.Height)==(long)w*h && tiles.All(t=>t.Width<=512 && t.Height<=512),"grid covers exact native image without channel multiplication");
}
var notices=new List<string>(); var calls=new List<bool>(); int resets=0;
int result=RifeInterpolator.RunPairWithFallback(cpu=>{calls.Add(cpu);if(!cpu)throw new OutOfMemoryException("DML OOM");return 42;},()=>true,notices.Add,default,()=>resets++);
Check(result==42 && calls.SequenceEqual(new[]{false,true}) && resets==1,"failed pair restarts once from CPU rather than returning partial GPU data");
Check(notices.Any(t=>t=="显存不足，当前帧对已回退至 CPU 推理，请考虑调低分块大小"),"OOM has required readable notice");
calls.Clear(); result=RifeInterpolator.RunPairWithFallback(cpu=>{calls.Add(cpu);return 7;},()=>true,notices.Add,default);
Check(result==7 && calls.SequenceEqual(new[]{false}),"next pair attempts GPU again");
using(var cancelled=new CancellationTokenSource()){
    cancelled.Cancel();calls.Clear();bool stopped=false;
    try{RifeInterpolator.RunPairWithFallback<int>(cpu=>{calls.Add(cpu);throw new OutOfMemoryException();},()=>true,notices.Add,cancelled.Token);}catch(OperationCanceledException){stopped=true;}
    Check(stopped && calls.Count<=1,"cancellation never launches CPU recompute");
}
Check(RifeInterpolator.IsOutOfMemory(new Exception("DML 0x8007000E")),"native OOM message classified");
string scratch=Path.Combine(Path.GetTempPath(),"SkyCamera-rife-model-check-"+Guid.NewGuid().ToString("N"));
var manager=new ModelManager(scratch);
Check(manager.MissingFiles().SequenceEqual(new[]{"RIFE/rife49.onnx"}) && !Directory.Exists(scratch),"only RIFE required without startup writes");
bool invalid=false;try{OnnxVideoModel.ValidateOutput([float.NaN],"test",16);}catch(VideoModelNumericalException){invalid=true;}
Check(invalid,"nonfinite model output rejected");
foreach(float bad in new[]{float.NaN,float.PositiveInfinity,-17f}) foreach(int offset in new[]{0,7,31,32}) {
    var tensor=new float[33];tensor[offset]=bad;bool rejected=false;
    try{OnnxVideoModel.ValidateOutput(tensor,"SIMD",16);}catch(VideoModelNumericalException){rejected=true;}
    Check(rejected,"vector validation rejects invalid value in every lane and tail");
}
foreach(var geometry in new[]{(1920,1008),(1920,1080),(67,65)}) {
    var shape=RifeInterpolator.TensorShape(geometry.Item1,geometry.Item2,512,32);
    var warmShape=RifeInterpolator.TensorShape(Math.Min(512,geometry.Item1),Math.Min(512,geometry.Item2),512,32);
    Check(shape==warmShape && shape.Width%64==0 && shape.Height%64==0,"preflight and every edge tile retain same DML input shape");
}
using(var profile=JsonDocument.Parse("[{\"args\":{\"provider\":\"DmlExecutionProvider\"}},{\"args\":{\"provider\":\"CPUExecutionProvider\"}},{\"args\":{}},{\"name\":\"initialization\"}]"))
    Check(OnnxVideoModel.SummarizeProviders(profile.RootElement)==(1,1),"GPU verification uses executed provider events rather than selection label");
var colors=new VideoFrame(2,1,new byte[]{255,0,64,0,255,128});var padded=new float[3*4*2+64];colors.CopyPatchTo(-1,0,4,2,padded);
Check(padded[0]==1 && padded[2]==0 && padded[8]==0 && padded[10]==1 && Math.Abs(padded[16]-64/255f)<1e-6,"pooled patch preserves RGB channel order and replicated edges");
var restored=new VideoFrame(2,1,new byte[6]);restored.Paste(padded,4,2,1,0,0,0,2,1);
Check(restored.Rgb.SequenceEqual(colors.Rgb),"direct-span paste retains exact pixels and cropping");

if(args.Length==4 && args[0] is "--integration" or "--native-integration"){
    string models=Path.GetFullPath(args[1]),tools=Path.GetFullPath(args[2]),output=Path.GetFullPath(args[3]);Directory.CreateDirectory(output);
    string ffmpeg=Path.Combine(tools,"ffmpeg.exe"),probe=Path.Combine(tools,"ffprobe.exe");
    var options=new VideoOptions{ModelRoot=models,FfmpegPath=ffmpeg,FfprobePath=probe,WorkRoot=Path.Combine(output,"work")};
    Check(new ModelManager(models).MissingFiles().Count==0,"bundled RIFE present without other video models");
    var logs=new List<string>();
    var existingProfiles=Directory.GetFiles(Environment.CurrentDirectory,"onnxruntime_profile*.json").ToHashSet(StringComparer.OrdinalIgnoreCase);
    var constant=new VideoFrame(67,65,Enumerable.Repeat((byte)96,67*65*3).ToArray());
    using(var rife=new RifeInterpolator(new ModelManager(models).RifePath,options,logs.Add)){
        rife.Preflight(constant.Width,constant.Height);
        Check(rife.ProviderStatus.Contains("已验证"),"real RIFE preflight verifies DML operator execution");
        var frames=rife.InterpolatePair(constant,constant,3);
        Check(frames.Count==2 && frames.All(f=>f.Width==67 && f.Height==65 && f.Rgb.All(b=>Math.Abs(b-96)<4)),"real GPU RIFE odd frame padding crops back unchanged RGB geometry");
    }
    Check(logs.Any(x=>x.Contains("DirectML")) || logs.Any(x=>x.Contains("GPU")),"GPU selection or fallback is logged");
    Check(Directory.GetFiles(Environment.CurrentDirectory,"onnxruntime_profile*.json").All(existingProfiles.Contains),
        "real GPU profiling never creates unlisted files in the application working directory");
    var cpuNotices=new List<string>();
    using(var fallback=new RifeInterpolator(new ModelManager(models).RifePath,options with {DeviceId=int.MaxValue},cpuNotices.Add)) fallback.Preflight(64,64);
    Check(cpuNotices.Any(x=>x.Contains("回退 CPU")),"invalid DirectML adapter has working explicit CPU fallback");
    var cases=args[0]=="--native-integration" ? new[]{("native-1080p",1920,1080,true)} : new[]{("audio",530,66,true),("odd-silent",67,65,false)};
    foreach(var (name,w,h,audio) in cases){
        string input=Path.Combine(output,name+"-input.mp4"),destination=Path.Combine(output,name+"-rife.mp4");
        var create=new List<string>{"-hide_banner","-loglevel","error","-n","-f","lavfi","-i",$"testsrc2=size={w}x{h}:rate=3:duration=2"};
        if(!audio){create=["-hide_banner","-loglevel","error","-n","-f","lavfi","-i",$"nullsrc=size={w}x{h}:rate=3:duration=2,format=rgb24"] ;}
        if(audio)create.AddRange(["-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=2","-f","lavfi","-i","sine=frequency=880:sample_rate=48000:duration=2","-map","0:v","-map","1:a","-map","2:a","-c:a","aac"]);
        create.AddRange(["-c:v","libx264","-pix_fmt",w%2==0&&h%2==0?"yuv420p":"yuv444p",input]);
        await Run(ffmpeg,create);
        var progress=new List<VideoProgress>();logs.Clear();
        var watch=Stopwatch.StartNew();
        var processed=await new VideoPipeline().RunAsync(input,destination,options,new ImmediateProgress<VideoProgress>(progress.Add),logs.Add);
        var source=await FfmpegTools.ProbeAsync(probe,input);var info=await FfmpegTools.ProbeAsync(probe,destination);
        Check(processed.Width==w && processed.Height==h && info.Width==w && info.Height==h && Math.Abs(info.FrameRate-6)<.01,"pipeline preserves native dimensions and doubles rate "+name);
        Check(processed.FrameCount==12 && Math.Abs(info.Duration-source.Duration)<.06 && info.HasAudio==audio,"frame count duration and audio presence retained "+name);
        string counted=await Run(probe,["-v","error","-select_streams","v:0","-count_frames","-show_entries","stream=nb_read_frames","-of","csv=p=0",destination]);
        Check(counted.Trim()=="12","encoded frame count matches reported result "+name);
        if(audio){
            for(int track=0;track<2;track++){
                string hash0=await Run(ffmpeg,["-v","error","-i",input,"-map",$"0:a:{track}","-c:a","copy","-f","hash","-hash","sha256","pipe:1"]);
                string hash1=await Run(ffmpeg,["-v","error","-i",destination,"-map",$"0:a:{track}","-c:a","copy","-f","hash","-hash","sha256","pipe:1"]);
                Check(hash0==hash1,"audio packet payloads bit-identical after remux track "+track);
            }
        }
        Check(progress.Where(p=>p.Stage=="RIFE / 编码").All(p=>p.TotalUnits==12 && p.CompletedUnits<=12 && p.Message.Contains("总帧数")),"frame-based progress no block countdown "+name);
        Check(progress.Zip(progress.Skip(1)).All(p=>p.First.Fraction<=p.Second.Fraction),"progress does not retreat during inference encoding and mux "+name);
        Check(!Directory.EnumerateDirectories(options.WorkRoot).Any(),"temporary raw frames cleaned "+name);
        Check(!logs.Any(x=>x.Contains("回退 CPU") || x.Contains("CPU 重算")),"real pipeline retained DirectML GPU "+name);
        Check(logs.Any(x=>x.Contains("GPU 算子事件")),"pipeline verifies actual GPU operators "+name);
        Check(progress.Any(x=>x.Backend.Contains("已验证")),"progress retains verified backend across encoding writes "+name);
        Check(logs.Any(x=>x.Contains("视频编码：")),"encoding device explicitly logged "+name);
        if(name=="native-1080p") Check(logs.Any(x=>x.Contains("NVIDIA NVENC") && x.Contains("预检通过")),"native NVIDIA GPU hardware encoding tested rather than assumed");
        Console.WriteLine($"INTEGRATION {name} elapsed={watch.Elapsed} output={destination}");
        using var stop=new CancellationTokenSource();
        string aborted=Path.Combine(output,name+"-cancel.mp4");bool wasCancelled=false;
        try{await new VideoPipeline().RunAsync(input,aborted,options,new ImmediateProgress<VideoProgress>(p=>{if(p.Stage=="RIFE / 编码")stop.Cancel();}),token:stop.Token);}catch(OperationCanceledException){wasCancelled=true;}
        Check(wasCancelled && !File.Exists(aborted) && !Directory.EnumerateDirectories(options.WorkRoot).Any(),"in-flight cancellation leaves no partial output or work "+name);
    }
}
Console.WriteLine($"{checks} RIFE video checks passed");

static async Task<string> Run(string tool,IEnumerable<string> args){
    var start=new ProcessStartInfo(tool){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
    foreach(string arg in args) start.ArgumentList.Add(arg);
    using var child=Process.Start(start)!;var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
    await child.WaitForExitAsync();if(child.ExitCode!=0)throw new Exception(await stderr);return await stdout;
}
sealed class ImmediateProgress<T>(Action<T> report):IProgress<T>{public void Report(T value)=>report(value);}
