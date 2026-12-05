using InfiniteEnergy.Camera;

internal static class CameraCurveQualityChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var source=CameraFilterChecks.Source(); var crop=new CameraCrop(0,0,1920,1008);
        var neutral=CameraProfessional.Default with { Enabled=true };
        byte[] Build(CameraProfessional pro, CameraPhotoQuality quality=null)=>CameraSceneShader.Build(source,crop,1920,1008,0,CameraFilter.None,pro,null,quality);
        var lift=CurveFixtures.LegacyIdentity.Move(2,220,360).Move(4,480,650).Move(6,790,850);
        var lowered=CurveFixtures.LegacyIdentity.Move(4,500,300);
        check(CameraToneCurve.Identity.IsIdentity && Enumerable.Range(0,1001).All(i=>CameraToneCurve.Identity.Evaluate(i/1000f)==i/1000f),
            "identity tone curve retains exact input values");
        check(CameraToneCurve.Identity.Points.Length == 2 && CameraToneCurve.Identity.Segments().Length == 1,
            "new curves start with only the two protected endpoints");
        var many = CurveFixtures.LegacyIdentity;
        for (int i = 0; i < 9; i++)
            many = many.Move(i, i * 125, i % 2 == 0 ? 150 : 850);
        var manyShader = Build(neutral with { BlueCurve = many });
        check(many.Points.All(p => Math.Abs(CameraFilterChecks.Grade(manyShader, new[] { .2f, .4f, p.X / 1000f, .7f },
            new[] { .5f, .5f })[2] - p.Y / 1000f) < .00002f), "generated shader passes through all nine independently edited nodes");
        var random = new Random(20261124); var dragged = CurveFixtures.LegacyIdentity;
        for (int i = 0; i < 5000; i++) dragged = dragged.Move(random.Next(9), random.Next(-2000, 3000), random.Next(-2000, 3000));
        dragged.Validate(); var prepared = dragged.Segments();
        check(dragged.Points.Zip(dragged.Points.Skip(1), (a, b) => b.X - a.X).All(g => g >= 1)
            && Enumerable.Range(0, 1001).All(i => Math.Abs(CameraToneCurve.Evaluate(i / 1000f, prepared) - dragged.Evaluate(i / 1000f)) < .000001f),
            "5000 boundary drags retain ordered nodes and precomputed render coefficients match evaluation");
        check(lift.Move(4,-100,2000).Points[4]==new CameraCurvePoint(376,1000)
            && lift.Move(0,500,-30).Points[0]==new CameraCurvePoint(0,0),"curve drag bounds points and prevents crossed input positions");
        foreach(var (index,point) in new[]{(4,new CameraCurvePoint(220,300)),(8,new CameraCurvePoint(999,1000)),(2,new CameraCurvePoint(250,-1))})
        {
            bool rejected=false; try{var p=lift.Points;p[index]=point;Build(neutral with { RedCurve=CameraToneCurve.FromPoints(p) });}catch(ArgumentOutOfRangeException){rejected=true;}
            check(rejected,"invalid curve cannot be published to scene shader");
        }
        CurveFixtures.CheckDynamic(check, Build);
        foreach(var curve in new[]{lift,lowered,CurveFixtures.LegacyIdentity.Move(0,0,100).Move(8,1000,900),CurveFixtures.LegacyIdentity.Move(1,10,1000).Move(2,20,0).Move(7,990,1000)})
        {
            var shader=Build(neutral with { RedCurve=curve });
            bool same=true,bounded=true,alpha=true;
            for(int i=0;i<=1400;i++)
            {
                float input=i/1000f;var pixel=new[]{input,.37f,.61f,.7f};
                var output=CameraFilterChecks.Grade(shader,pixel,new[]{.5f,.5f});
                same &= Math.Abs(output[0]-curve.Evaluate(input))<.00002f && output[1]==pixel[1] && output[2]==pixel[2];
                bounded &= output.All(float.IsFinite) && output.All(v=>v>=0) && output[0]<=Math.Max(1,input);
                alpha &= output[3]==pixel[3];
            }
            check(same&&bounded&&alpha,"shader executes smooth curve coefficients with preserved other channels, HDR and alpha");
            check(curve.Points.All(p=>Math.Abs(curve.Evaluate(p.X/1000f)-p.Y/1000f)<.00001),"smooth tone curve passes through every draggable knot");
        }
        var all=neutral with { MasterCurve=lift,RedCurve=lowered,GreenCurve=lift,BlueCurve=lowered,Guides=CameraGuides.Thirds };
        var color=new[]{.24f,.47f,.76f,.4f};var adjusted=CameraFilterChecks.Grade(Build(all.ForPhoto),color,new[]{.45f,.43f});
        check(Math.Abs(adjusted[0]-lowered.Evaluate(lift.Evaluate(color[0])))<.00002
            && Math.Abs(adjusted[1]-lift.Evaluate(lift.Evaluate(color[1])))<.00002
            && Math.Abs(adjusted[2]-lowered.Evaluate(lift.Evaluate(color[2])))<.00002,
            "master and RGB channel curves mix in sequence in the saved-photo shader");
        check(all.PhotoAdjustments && all.ForPhoto.RedCurve==lowered && all.ForPhoto.MasterCurve==lift && all.ForPhoto.Guides==CameraGuides.None,
            "curves independently enable photo processing and shutter snapshot keeps curves without guides");
        var quality=new CameraPhotoQuality { Enabled=true,Detail=70 };
        var detailShader=Build(neutral,quality);
        var flat=CameraFilterChecks.Grade(detailShader,color,new[]{.5f,.5f});
        check(Enumerable.Range(0,4).All(c=>Math.Abs(flat[c]-color[c])<.000001),"detail enhancement preserves flat colors and alpha");
        var taps=new List<(float U,float V)>();
        var sharp=CameraFilterChecks.Grade(detailShader,new[]{.5f,.5f,.5f,.4f},new[]{.5f,.5f},(u,v)=>
        {taps.Add((u,v));return u>.5f?new[]{.9f,.9f,.9f,.4f}:new[]{.1f,.1f,.1f,.4f};},960,504);
        check(sharp[0]>.5f&&sharp[0]<=.9f&&sharp[3]==.4f&&taps.Count==4
            &&Math.Abs(taps.Max(p=>p.U)-.5f-1f/960)<.000001,"detail enhancement samples actual scene texels and strengthens detail within local range");
        foreach(var pixel in new[]{new[]{0f,0f,0f,1f},new[]{8f,2f,1f,.2f}})
        {
            var output=CameraFilterChecks.Grade(detailShader,pixel,new[]{.5f,.5f},(_,_)=>new[]{.2f,.3f,.4f,1f});
            check(output.All(float.IsFinite)&&output.All(v=>v>=0)&&output[3]==pixel[3],"detail extremes preserve finite nonnegative HDR and alpha");
        }
        check(Build(neutral,quality with { Detail=0 }).SequenceEqual(Build(neutral))
            && Build(neutral,quality with { Enabled=false }).SequenceEqual(Build(neutral)),"zero-detail and disabled quality produce the unsharpened scene shader");
        check(quality.RenderSize(1920,1009)==(3840,2018)
            && (quality with{RenderPercent=150}).RenderSize(1920,1009)==(2880,1513)
            && (quality with{Enabled=false}).RenderSize(1920,1009)==(1920,1009),
            "photo render planning scales dimensions only when quality is enabled");
        check(quality.RenderSize(3840,2160)==(3840,2160) && quality.RenderSize(8192,800)==(8192,800),
            "photo render planning preserves native size beyond bounded target allocation");
        foreach(int percent in new[]{0,101,300,int.MaxValue})
        {bool rejected=false;try{CameraPhotoQuality.Validate(quality with{RenderPercent=percent});}catch(ArgumentOutOfRangeException){rejected=true;}check(rejected,"unsupported photo resolution scale is rejected");}
        foreach(int invalid in new[]{-1,101})
        {bool rejected=false;try{Build(neutral,quality with { Detail=invalid });}catch(ArgumentOutOfRangeException){rejected=true;}check(rejected,"invalid photo detail level is rejected");}
    }
}
