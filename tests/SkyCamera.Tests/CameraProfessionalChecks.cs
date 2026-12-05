using InfiniteEnergy.Camera;

internal static class CameraProfessionalChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var source = CameraFilterChecks.Source();
        var native = new CameraCrop(0, 0, 1920, 1008);
        var square = CameraAspects.Crop(1920, 1008, CameraAspect.Square);
        var neutral = CameraProfessional.Default with { Enabled = true };
        byte[] Build(CameraProfessional pro, CameraCrop? crop = null, CameraCrop? meter = null) =>
            CameraSceneShader.Build(source, crop ?? native, 1920, 1008, 0, CameraFilter.None, pro, meter);
        float[] pixel = { .12f, .24f, .48f, .7f }, uv = { .5f, .5f };
        float[] Apply(CameraProfessional pro, Func<float, float, float[]> sample = null) => CameraFilterChecks.Grade(Build(pro), pixel, uv, sample);
        check(!CameraProfessional.Default.Active && !neutral.Active && !neutral.PhotoAdjustments,
            "professional mode starts disabled and enabled neutral settings avoid unnecessary processing");
        check(Build(neutral).SequenceEqual(Build(CameraProfessional.Default))
            && Build(neutral with { Enabled = false, ExposureThirds = 12 }).SequenceEqual(Build(neutral)),
            "neutral or disabled professional grading preserves the original shader byte for byte");
        check(CameraSceneController.ConfigStart >= CameraSceneLayout.CodeBytes + CameraSceneLayout.StateBytes && CameraSceneController.ConfigStart % 4096 == 0,
            "immutable shader configs begin after the complete native diagnostic state");
        foreach (var invalid in new[] { neutral with { Temperature=1999 }, neutral with { Temperature=6550 },
            neutral with { Tint=101 }, neutral with { Tint=3 }, neutral with { ExposureThirds=16 },
            neutral with { Iso=50 }, neutral with { Shutter=0 }, neutral with { Metering=(CameraMetering)99 }, neutral with { Guides=(CameraGuides)99 } })
        {
            bool rejected=false;
            try { Build(invalid); } catch (ArgumentOutOfRangeException) { rejected=true; }
            check(rejected, "invalid professional input is rejected before shader publication");
        }
        var bright = Apply(neutral with { ExposureThirds=3 });
        var dim = Apply(neutral with { ExposureThirds=-3 });
        check(Enumerable.Range(0,3).All(c=>Math.Abs(bright[c]-pixel[c]*2)<.00001 && Math.Abs(dim[c]-pixel[c]/2)<.00001)
            && bright[3]==pixel[3], "generated exposure arithmetic doubles or halves linear light per EV and preserves alpha");
        check(Apply(neutral with { Iso=200 }).SequenceEqual(bright)
            && Enumerable.Range(0,3).All(c=>Math.Abs(Apply(neutral with { Shutter=250 })[c]-pixel[c]/2)<.00001),
            "ISO and shutter controls change rendered exposure instead of game timing");
        check(Apply(neutral with { Iso=200, Shutter=250 }).SequenceEqual(pixel),
            "reciprocal ISO and shutter changes preserve exposure");
        foreach (int invalid in new[] { -101, 101 })
        {
            bool rejected = false; try { Build(neutral with { Contrast = invalid }); } catch (ArgumentOutOfRangeException) { rejected = true; }
            check(rejected, "invalid contrast is rejected before shader publication");
        }
        var stronger = Apply(neutral with { Contrast = 50 });
        var softer = Apply(neutral with { Contrast = -50 });
        check(stronger[0] < pixel[0] && stronger[1] > pixel[1] && stronger[2] > pixel[2]
            && softer[0] > pixel[0] && softer[2] < pixel[2] && stronger[3] == pixel[3],
            "contrast separates shadows and highlights around scene mid-gray while negative contrast softens them");
        var gray = CameraFilterChecks.Grade(Build(neutral with { Contrast = 100 }), new[] { .18f, .18f, .18f, .7f }, uv);
        check(gray.Take(3).All(v => Math.Abs(v - .18f) < .000001f), "contrast preserves its 18 percent pivot");
        bool contrastSafe = true;
        foreach (int amount in Enumerable.Range(-100, 201).Where(v => v != 0))
        {
            var settings = neutral with { Contrast = amount, Guides = CameraGuides.Cross };
            var output = CameraFilterChecks.Grade(Build(settings.ForPhoto), new[] { 0f, 1f, 8f, .7f }, uv);
            contrastSafe &= output.All(float.IsFinite) && output.All(v => v >= 0) && output[3] == .7f && settings.ForPhoto.Contrast == amount;
        }
        check(contrastSafe && (neutral with { Contrast = 1 }).PhotoAdjustments, "all contrast positions preserve HDR and photo settings without composition guides");
        var warm=Apply(neutral with { Temperature=10000 });
        var cool=Apply(neutral with { Temperature=3000 });
        var tint=Apply(neutral with { Tint=70 });
        check(warm[0]/pixel[0]>warm[2]/pixel[2] && cool[0]/pixel[0]<cool[2]/pixel[2]
            && tint[0]/pixel[0]>tint[1]/pixel[1], "white balance generates warm, cool and magenta channel adaptation");
        foreach (var mode in new[] { CameraMetering.Matrix, CameraMetering.CenterWeighted, CameraMetering.Spot })
        {
            var pro=neutral with { Metering=mode };
            var result=Apply(pro, (_,_)=>new[]{.09f,.09f,.09f,1f});
            check(Enumerable.Range(0,3).All(c=>Math.Abs(result[c]-pixel[c]*2)<.00001), mode+" meters scene luminance toward 18 percent gray");
            var samples=new List<(float X,float Y)>();
            CameraFilterChecks.Grade(Build(pro,native,square), pixel, uv, (x,y)=> { samples.Add((x,y)); return pixel; });
            check(samples.Count==9 && samples.All(p=>p.X>=square.X/1920f && p.X<(square.X+square.Width)/1920f),
                mode+" samples only the selected capture rectangle even on an unmasked photo shader");
            float span=samples.Max(p=>p.X)-samples.Min(p=>p.X);
            check(mode==CameraMetering.Spot ? span<.04f : span>.45f, mode+" uses the intended metering coverage");
            check(Apply(pro,(_,_)=>new[]{0f,0f,0f,1f}).All(float.IsFinite)
                && Apply(pro,(_,_)=>new[]{100f,100f,100f,1f}).All(float.IsFinite), mode+" bounds exposure on black and HDR scenes");
        }
        var edgeScene = new Func<float,float,float[]>((x,y)=>x>.4f && x<.6f && y>.4f && y<.6f
            ? new[]{.04f,.04f,.04f,1f} : new[]{.8f,.8f,.8f,1f});
        var matrix=Apply(neutral with { Metering=CameraMetering.Matrix },edgeScene);
        var weighted=Apply(neutral with { Metering=CameraMetering.CenterWeighted },edgeScene);
        var spot=Apply(neutral with { Metering=CameraMetering.Spot },edgeScene);
        check(matrix[0]<weighted[0] && weighted[0]<spot[0], "metering choices respond differently to a backlit subject");
        foreach (var guide in new[] { CameraGuides.Thirds, CameraGuides.Golden, CameraGuides.Cross })
        {
            var pro=neutral with { Enabled=false, ExposureThirds=12, Temperature=10000, Guides=guide };
            float f=guide==CameraGuides.Thirds?1f/3:guide==CameraGuides.Golden?.381966f:.5f;
            var line=CameraFilterChecks.Grade(Build(pro,square),pixel,new[]{(square.X+square.Width*f)/1920,.4f});
            var outside=CameraFilterChecks.Grade(Build(pro,square),pixel,new[]{.03f,f});
            check(line[0]>pixel[0] && line[3]==pixel[3] && outside.SequenceEqual(pixel), guide+" draws inside the selected crop only");
            check(pro.Active && !pro.PhotoAdjustments && Build(pro.ForPhoto).SequenceEqual(Build(neutral)), guide+" remains independent of disabled grading and never adds guides to the saved photo shader");
            var validated = CameraProfessional.Validate(pro);
            check(validated.Guides == guide && validated.ExposureGain == 1 && validated.WhiteBalance == System.Numerics.Vector3.One,
                guide + " retains guides while neutralizing disabled professional adjustments");
            check(Build(pro, square).SequenceEqual(Build(neutral with { Guides=guide }, square)),
                guide + " uses the same guide rendering with professional grading on or off");
        }
        var combo=neutral with { Temperature=8200, ExposureThirds=2, Iso=400, Shutter=500, Metering=CameraMetering.Matrix, Guides=CameraGuides.Thirds };
        check(Build(combo.ForPhoto).SequenceEqual(Build(combo with { Guides=CameraGuides.None })) && combo.PhotoAdjustments,
            "photo config retains professional adjustments and removes only composition guides");
        foreach(var filter in Enum.GetValues<CameraFilter>())
        {
            var shader=CameraSceneShader.Build(source,square,1920,1008,65,filter,combo);
            check(shader.Length>source.Length && CameraFilterChecks.Grade(shader,pixel,uv).All(float.IsFinite),
                filter+" composes with professional adjustments and crop in one scene pipeline");
        }
        foreach(var kelvin in new[]{2000,6500,12000})
        foreach(var iso in CameraProfessional.IsoValues)
        foreach(var shutter in CameraProfessional.ShutterValues)
        foreach(var ev in new[]{-15,15})
        {
            var pro=neutral with { Temperature=kelvin, Iso=iso, Shutter=shutter, ExposureThirds=ev };
            var result=Apply(pro);
            if (!result.All(float.IsFinite) || result.Any(x=>x<0) || result[3]!=pixel[3]) throw new Exception("unsafe professional extreme");
        }
        check(true,"professional parameter extremes remain finite, nonnegative and preserve alpha");
    }
}
