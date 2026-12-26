using InfiniteEnergy.Camera;
using WpfApp1;

internal static class CameraShootingChecks
{
    internal static void Run(Action<bool,string> check)
    {
        check(CameraFilterPage.FilterChoices.All(f => !CameraFilters.IsSpecial(f))
            && CameraFilterPage.FilterChoices.Last() == CameraFilter.Cartoon && (int)CameraFilter.Cartoon == 15,
            "shooting effects leave grade picker without changing persisted cartoon ID");
        foreach (var effect in new[] {CameraFilter.Impact, CameraFilter.FishEye}) {
            var p = CameraProfessional.Default with { ShootingEffect = effect, EffectStrength = 80 };
            check(CameraProfessional.Validate(p).HasEffect && p.Active && p.ForPhoto.HasEffect && !p.PhotoAdjustments,
                "independent effect works without professional grading and survives photo path: " + effect);
            check(!(CameraProfessional.Validate(p with { EffectStrength = 0 }).HasEffect),
                "zero strength bypasses independent effect: " + effect);
            var profile = new CameraUserPreferences { SelectedEffect = effect, Professional = p }.Normalize();
            check(profile.SelectedEffect == effect && !profile.Professional.HasEffect && profile.Professional.EffectStrength == 80,
                "saved effect selection and strength restore with activation off: " + effect);
            var active = new CameraUserPreferences { SelectedEffect = effect, Professional = p with { Enabled = true, Contrast = 31 } };
            var reset = active.Reset(CameraConfigArea.ShootingEffects);
            check(reset.SelectedEffect == CameraFilter.Impact && !reset.Professional.HasEffect
                && reset.Professional.EffectStrength == CameraFilters.DefaultStrength
                && reset.Professional.Enabled && reset.Professional.Contrast == 31,
                "shooting effect defaults preserve active professional grading: " + effect);
            check(active.Reset(CameraConfigArea.Professional).Professional.ShootingEffect == effect
                && active.Reset(CameraConfigArea.Professional).Professional.EffectStrength == 80,
                "professional defaults preserve the independent shooting effect: " + effect);
        }
        int[][] bins = CameraHistogram.Calculate(new byte[] {0,0,0,255, 255,255,255,255, 0,0,255,128});
        check(bins.All(x => x.Sum() == 3) && bins[0][0] == 1 && bins[0][255] == 1
            && bins[0][54] == 1 && bins[1][255] == 2 && bins[2][255] == 1 && bins[3][255] == 1,
            "BGRA histogram uses luminance and correct RGB channels without alpha weighting");
        foreach (var invalid in new[] { CameraProfessional.Default with { ShootingEffect = CameraFilter.Cartoon },
            CameraProfessional.Default with { EffectStrength = 101 } }) {
            bool rejected=false;
            try { CameraProfessional.Validate(invalid); } catch (ArgumentOutOfRangeException) { rejected=true; }
            check(rejected,"invalid effect settings rejected before shader generation");
        }
    }
}
