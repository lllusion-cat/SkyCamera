using InfiniteEnergy.Camera;

internal static class CameraHslChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var source = CameraFilterChecks.Source();
        var full = new CameraCrop(0, 0, 1920, 1008);
        var neutral = CameraProfessional.Default with { Enabled = true };
        byte[] Build(CameraProfessional pro) => CameraSceneShader.Build(source, full, 1920, 1008, 0, CameraFilter.None, pro);
        float[] Apply(CameraProfessional pro, params float[] rgb) => CameraFilterChecks.Grade(Build(pro), rgb.Append(.37f).ToArray(), new[] { .5f, .5f });
        bool Near(float[] actual, params float[] expected) => expected.Select((v, i) => Math.Abs(actual[i] - v) < .000003f).All(v => v) && actual[3] == .37f;
        check(!neutral.HasHsl && !neutral.PhotoAdjustments && Build(neutral).SequenceEqual(Build(CameraProfessional.Default)),
            "neutral HSL bypasses shader arithmetic exactly");
        foreach (var invalid in new[] { neutral with { HueDegrees = -181 }, neutral with { HueDegrees = 181 },
            neutral with { HslSaturation = -101 }, neutral with { HslSaturation = 101 },
            neutral with { HslLightness = -101 }, neutral with { HslLightness = 101 } })
        {
            bool rejected = false; try { Build(invalid); } catch (ArgumentOutOfRangeException) { rejected = true; }
            check(rejected, "out-of-range HSL is rejected before shader publication");
        }
        var rotate = neutral with { HueDegrees = 120 };
        check(Near(Apply(rotate, 1, 0, 0), 0, 1, 0) && Near(Apply(rotate, 0, 1, 0), 0, 0, 1)
            && Near(Apply(rotate, 0, 0, 1), 1, 0, 0), "positive hue rotates red to green to blue in the generated shader");
        check(Near(Apply(rotate with { HueDegrees = -120 }, 1, 0, 0), 0, 0, 1)
            && Near(Apply(rotate with { HueDegrees = 180 }, 1, 0, 0), 0, 1, 1)
            && Near(Apply(rotate with { HueDegrees = -180 }, 1, 0, 0), 0, 1, 1), "negative hue and both half-turn endpoints wrap correctly");
        check(Near(Apply(neutral with { HslSaturation = -100 }, .8f, .4f, .2f), .5f, .5f, .5f),
            "minimum saturation produces HSL lightness grayscale rather than weighted luma");
        check(Near(Apply(neutral with { HslSaturation = -50 }, .8f, .4f, .2f), .65f, .45f, .35f)
            && Near(Apply(neutral with { HslSaturation = 50 }, .8f, .4f, .2f), .9f, .36666667f, .1f),
            "saturation smoothly reduces chroma or moves toward full color without changing HSL lightness");
        check(Near(Apply(neutral with { HslLightness = 50 }, 1, 0, 0), 1, .5f, .5f)
            && Near(Apply(neutral with { HslLightness = -50 }, 1, 0, 0), .5f, 0, 0), "lightness moves toward white or black rather than simulating EV");
        var pixels = new[] { new[] { 0f, 0f, 0f }, new[] { .5f, .5f, .5f }, new[] { 1f, 1f, 1f },
            new[] { 4f, 2f, .5f }, new[] { .00000001f, 0f, 0f }, new[] { .99f, .01f, .42f }, new[] { .01f, .99f, .42f } };
        foreach (var gray in new[] { 0f, .5f, 1f, 8f })
            check(Near(Apply(neutral with { HueDegrees = 137, HslSaturation = 100 }, gray, gray, gray), gray, gray, gray),
                "hue and saturation preserve neutral gray including HDR white");
        check(Near(Apply(rotate, 8, 0, 0), 0, 8, 0), "hue rotation retains HDR headroom and alpha");
        bool safe = true, black = true, white = true;
        foreach (int hue in new[] { -180, -120, -1, 0, 1, 120, 180 })
        foreach (int saturation in new[] { -100, -50, 0, 50, 100 })
        foreach (int lightness in new[] { -100, -50, 0, 50, 100 })
        {
            if (hue == 0 && saturation == 0 && lightness == 0) continue; // Exact neutral bypass is checked above.
            var shader = Build(neutral with { HueDegrees = hue, HslSaturation = saturation, HslLightness = lightness });
            foreach (var pixel in pixels)
            {
                var output = CameraFilterChecks.Grade(shader, pixel.Append(.37f).ToArray(), new[] { .5f, .5f });
                float headroom = Math.Max(1, pixel.Max());
                safe &= output.All(float.IsFinite) && output.Take(3).All(c => c >= 0 && c <= headroom + .000003f) && output[3] == .37f;
                if (lightness == -100) black &= output.Take(3).All(c => c == 0);
                if (lightness == 100) white &= output.Take(3).All(c => Math.Abs(c - headroom) < .000003f);
            }
        }
        check(safe && black && white, "HSL combinations keep black, gray, near-black and HDR inputs finite with exact endpoint lightness");
        bool reversible = true;
        foreach (int degrees in Enumerable.Range(-180, 361))
        {
            if (degrees == 0) continue;
            var forward = neutral with { HueDegrees = degrees };
            var inverse = forward with { HueDegrees = -degrees };
            var color = new[] { .17f, .61f, .38f };
            var shifted = Apply(forward, color);
            reversible &= Near(Apply(inverse, shifted.Take(3).ToArray()), color);
        }
        check(reversible, "all 361 hue positions can rotate back without losing saturation or lightness");
        var adjusted = neutral with { HueDegrees = 120, HslSaturation = -25, HslLightness = 20 };
        var curves = adjusted with { MasterCurve = CurveFixtures.LegacyIdentity.Move(4, 500, 650), RedCurve = CurveFixtures.LegacyIdentity.Move(4, 500, 300) };
        var hsl = Apply(adjusted, .2f, .6f, .4f);
        var combined = Apply(curves, .2f, .6f, .4f);
        check(Near(combined, curves.RedCurve.Evaluate(curves.MasterCurve.Evaluate(hsl[0])),
            curves.MasterCurve.Evaluate(hsl[1]), curves.MasterCurve.Evaluate(hsl[2])), "HSL runs before master and RGB channel curves");
        var guides = curves with { Guides = CameraGuides.Thirds };
        check(adjusted.PhotoAdjustments && adjusted.Active && guides.ForPhoto.HasHsl
            && Build(guides.ForPhoto).SequenceEqual(Build(curves)), "HSL independently activates photo processing and survives the photo snapshot without guides");
        check(Build(adjusted with { Enabled = false }).SequenceEqual(Build(neutral)), "disabled professional mode bypasses stored HSL preferences");
    }
}
