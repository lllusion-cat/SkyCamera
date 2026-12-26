using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

// Transforms only the two scene samplers in the verified native display shader.
// HUD, tonemapping, lens transforms and output encoding remain native instructions.
internal static class CameraSceneShader
{
    internal const int GaussianStep = 8;
    internal const int CartoonLevels = 5;
    internal const float CartoonSampleSpacing = 1.5f;
    private sealed record Instruction(int Op, uint[] A);
    internal static byte[] Build(byte[] source, CameraCrop crop, int width, int height, int filterStrength = 0,
        CameraFilter filter = CameraFilter.OldMovie, CameraProfessional professional = null, CameraCrop? meteringCrop = null, CameraPhotoQuality quality = null, CameraFocusMarker marker = null)
    {
        filterStrength = CameraFilters.Effective(filter, filterStrength);
        professional = CameraProfessional.Validate(professional);
        quality = CameraPhotoQuality.Validate(quality);
        if (source.Length < 20 || source.Length % 4 != 0 || width < 8 || height < 8
            || crop.X < 0 || crop.Y < 0 || crop.Width < 1 || crop.Height < 1
            || crop.X + crop.Width > width || crop.Y + crop.Height > height)
            throw new InvalidDataException("场景遮罩参数无效");
        uint[] header = new uint[5]; Buffer.BlockCopy(source, 0, header, 0, 20);
        if (header[0] != 0x07230203 || header[1] != 0x00010500 || header[4] != 0 || header[3] > 100000)
            throw new InvalidDataException("场景着色器版本未支持");
        var instructions = new List<Instruction>();
        for (int at = 20; at < source.Length;)
        {
            uint word = BitConverter.ToUInt32(source, at); int count = (int)(word >> 16);
            if (count == 0 || count > (source.Length - at) / 4) throw new InvalidDataException("场景着色器损坏");
            var args = new uint[count - 1]; Buffer.BlockCopy(source, at + 4, args, 0, args.Length * 4);
            instructions.Add(new((int)(word & 65535), args)); at += count * 4;
        }
        uint next = header[3]; uint Id() => next++;
        var declarations = new List<Instruction>(); var functions = new List<Instruction>();
        void D(int op, params uint[] args) => declarations.Add(new(op, args));
        void F(int op, params uint[] args) => functions.Add(new(op, args));
        uint Type(int op, params uint[] shape) => instructions.Single(i => i.Op == op && i.A.Skip(1).SequenceEqual(shape)).A[0];
        uint f32 = Type(22, 32), v2 = Type(23, f32, 2), v4 = Type(23, f32, 4);
        uint image = Type(25, f32, 1, 0, 0, 0, 1, 0), sampled = Type(27, image);
        uint boolean = Type(20), sint = Type(21, 32, 1);
        uint iv2 = Id(); D(23, iv2, sint, 2);
        uint zeroInt = Id(); D(43, sint, zeroInt, 0);
        uint Constant(float value) { uint id = Id(); D(43, f32, id, (uint)BitConverter.SingleToInt32Bits(value)); return id; }
        uint zero = Constant(0), one = Constant(1);
        uint glsl = instructions.Single(i => i.Op == 11 && System.Text.Encoding.ASCII.GetString(
            i.A.Skip(1).SelectMany(BitConverter.GetBytes).ToArray()).TrimEnd('\0') == "GLSL.std.450").A[0];
        var bindings = instructions.Where(i => i.Op == 71 && i.A[1] == 33).ToDictionary(i => i.A[0], i => i.A[2]);
        var sets = instructions.Where(i => i.Op == 71 && i.A[1] == 34).ToDictionary(i => i.A[0], i => i.A[2]);
        uint fragCoord = instructions.FirstOrDefault(i => i.Op == 71 && i.A[1] == 11 && i.A[2] == 15)?.A[0] ?? 0;
        var annotations = new List<Instruction>(); bool addedPosition = fragCoord == 0;
        if (addedPosition)
        {
            uint ptr = instructions.FirstOrDefault(i => i.Op == 32 && i.A[1] == 1 && i.A[2] == v4)?.A[0] ?? 0;
            if (ptr == 0) { ptr = Id(); D(32, ptr, 1, v4); }
            fragCoord = Id(); D(59, ptr, fragCoord, 1); annotations.Add(new(71, new[] { fragCoord, 11u, 15u }));
        }
        var roots = instructions.Where(i => i.Op == 61).ToDictionary(i => i.A[1], i => i.A[2]);
        uint x0 = Constant(crop.X), y0 = Constant(crop.Y), x1 = Constant(crop.X + crop.Width), y1 = Constant(crop.Y + crop.Height);
        uint signature = Id(); D(33, signature, v4, v4, sampled, v2);
        uint helper = Id(), original = Id(), tex = Id(), uv = Id(), entry = Id(), blurred = Id(), end = Id();
        F(54, v4, helper, 0, signature); F(55, v4, original); F(55, sampled, tex); F(55, v2, uv); F(248, entry);
        uint position = Id(), x = Id(), y = Id(); F(61, v4, position, fragCoord); F(81, f32, x, position, 0); F(81, f32, y, position, 1);
        uint l = Id(), r = Id(), t = Id(), b = Id(), lr = Id(), tb = Id(), outside = Id();
        F(184, boolean, l, x, x0); F(190, boolean, r, x, x1); F(184, boolean, t, y, y0); F(190, boolean, b, y, y1);
        F(166, boolean, lr, l, r); F(166, boolean, tb, t, b); F(166, boolean, outside, lr, tb);
        F(247, end, 0); F(250, outside, blurred, end); F(248, blurred);
        uint rawImage = Id(), size = Id(), floatSize = Id(), step = Id(), ones = Id();
        D(44, v2, ones, one, one);
        F(100, image, rawImage, tex); F(103, iv2, size, rawImage, zeroInt); F(111, v2, floatSize, size); F(136, v2, step, ones, floatSize);
        // A normalized 5 x 5 Gaussian. Sample offsets are in native scene texels.
        float[] weights = { .06135958f, .24477094f, .38773896f, .24477094f, .06135958f };
        uint sum = 0;
        for (int j = 0; j < 5; j++) for (int i = 0; i < 5; i++)
        {
            uint offset = Id(); D(44, v2, offset, Constant((i - 2) * GaussianStep), Constant((j - 2) * GaussianStep));
            uint delta = Id(), coord = Id(), tap = Id(), weighted = Id();
            F(133, v2, delta, offset, step); F(129, v2, coord, uv, delta);
            F(88, v4, tap, tex, coord, 2, zero); F(142, v4, weighted, tap, Constant(weights[i] * weights[j]));
            if (sum == 0) sum = weighted;
            else { uint added = Id(); F(129, v4, added, sum, weighted); sum = added; }
        }
        F(249, end); F(248, end);
        uint result = Id(); F(245, v4, result, original, entry, sum, blurred); F(254, result); F(56);
        uint BuildFilter(CameraFilter kind, int blendStrength)
        {
            if (blendStrength == 0 || kind == CameraFilter.None) return 0;
            // Grade only the full-resolution scene sampler. Native bloom, HUD,
            // tonemapping and output transfer functions remain game instructions.
            bool art = CameraFilters.IsArt(kind), spatial = CameraFilters.IsSpatial(kind);
            uint filterSignature = Id();
            if (spatial) D(33, filterSignature, v4, v4, sampled, v2);
            else D(33, filterSignature, v4, v4, v2);
            uint generatedHelper = Id(); uint color = Id(), coord = Id();
            F(54, v4, generatedHelper, 0, filterSignature); F(55, v4, color);
            uint sceneTexture = 0;
            if (spatial) { sceneTexture = Id(); F(55, sampled, sceneTexture); }
            F(55, v2, coord); F(248, Id());
            uint Extract(uint value, uint component) { uint id = Id(); F(81, f32, id, value, component); return id; }
            uint Op(int op, uint a, uint b) { uint id = Id(); F(op, f32, id, a, b); return id; }
            uint Ext(uint op, params uint[] args) { uint id = Id(); F(12, new[] { f32, id, glsl, op }.Concat(args).ToArray()); return id; }
            uint Mul(uint a, float b) => Op(133, a, Constant(b));
            uint Add(uint a, uint b) => Op(129, a, b);
            uint cr = Extract(color, 0), cg = Extract(color, 1), cb = Extract(color, 2), alpha = Extract(color, 3);
            uint luminance = Ext(40, Add(Add(Mul(cr, .2126f), Mul(cg, .7152f)), Mul(cb, .0722f)), zero);
            uint u = Extract(coord, 0), v = Extract(coord, 1);
            uint nx = Op(131, Mul(u, 2), one), ny = Op(131, Mul(v, 2), one);
            uint radius = Add(Op(133, nx, nx), Op(133, ny, ny));
            uint vignette = Ext(40, Constant(.65f), Op(131, one, Mul(radius, .22f)));
            // Stable spatial grain: changing camera mode never introduces an artificial flashing frame.
            uint px = Ext(8, Mul(u, width)), py = Ext(8, Mul(v, height));
            uint hash = Ext(13, Add(Mul(px, 12.9898f), Mul(py, 78.233f)));
            uint grain = Mul(Op(131, Ext(10, Mul(hash, 43758.5453f)), Constant(.5f)), .035f);
            uint Channel(uint native, float tint, float lift)
            {
                uint aged = Ext(40, zero, Add(Op(133, Add(Mul(luminance, tint * .92f), Constant(lift)), vignette), grain));
                return Add(native, Mul(Op(131, aged, native), blendStrength / 100f));
            }
            uint filtered = Id();
            if (kind == CameraFilter.OldMovie)
                F(80, v4, filtered, Channel(cr, 1.08f, .025f), Channel(cg, .91f, .020f), Channel(cb, .72f, .015f), alpha);
            else if (CameraFilters.IsSpecial(kind))
            {
                // 在原生场景采样上处理空间效果，不修改 HUD、相机投影或角色位置。
                // 使用屏幕像素计算中心和半径：宽屏/竖屏的同等像素距离具有相同效果。
                uint pos = Id(); F(61, v4, pos, fragCoord);
                uint dx = Op(131, Extract(pos, 0), Constant(crop.X + crop.Width * .5f));
                uint dy = Op(131, Extract(pos, 1), Constant(crop.Y + crop.Height * .5f));
                uint du = Mul(dx, 1f / width), dv = Mul(dy, 1f / height);
                uint distanceSquared = Add(Op(133, dx, dx), Op(133, dy, dy));
                uint radial = Ext(43, Mul(distanceSquared, 4f / ((float)crop.Width * crop.Width + (float)crop.Height * crop.Height)), zero, one);
                uint raw = Id(), dimensions = Id(), dimensionsF = Id();
                F(100, image, raw, sceneTexture); F(103, iv2, dimensions, raw, zeroInt); F(111, v2, dimensionsF, dimensions);
                uint halfU = Op(136, Constant(.5f), Extract(dimensionsF, 0));
                uint halfV = Op(136, Constant(.5f), Extract(dimensionsF, 1));
                uint Sample(uint offset)
                {
                    // 保留原生采样坐标（包括抖动/渲染缩放），只叠加径向位移。
                    uint tu = Ext(43, Op(131, u, Op(133, du, offset)), halfU, Op(131, one, halfU));
                    uint tv = Ext(43, Op(131, v, Op(133, dv, offset)), halfV, Op(131, one, halfV));
                    uint at = Id(), tap = Id(); F(80, v2, at, tu, tv); F(88, v4, tap, sceneTexture, at, 2, zero);
                    return tap;
                }
                // 框外沿用原生高斯遮罩，不从清晰纹理重新采样，防止裁切区域泄漏。
                uint Compare(int op, uint a, uint b) { uint id = Id(); F(op, boolean, id, a, b); return id; }
                uint inside = Compare(167, Compare(167, Compare(190, Extract(pos, 0), x0), Compare(184, Extract(pos, 0), x1)),
                    Compare(167, Compare(190, Extract(pos, 1), y0), Compare(184, Extract(pos, 1), y1)));
                uint active = Id(), passthrough = Id(), merge = Id();
                F(247, merge, 0); F(250, inside, active, passthrough); F(248, active);
                uint red, green, blue;
                float strength = blendStrength / 100f;
                if (kind == CameraFilter.FishEye)
                {
                    // 有界反向镜头映射：中心放大，四角保持满幅，不出现黑边。
                    // 强度改变采样位置而非混合两幅图，避免变形边缘产生重影。
                    uint scale = Op(136, one, Add(one, Mul(Op(131, one, radial), 1.8f * strength)));
                    uint lens = Sample(Op(131, one, scale));
                    red = Extract(lens, 0); green = Extract(lens, 1); blue = Extract(lens, 2);
                }
                else
                {
                    // 固定 12 个采样，开销与强度无关；中心区域保持清晰。
                    uint envelope = Ext(43, Mul(Op(131, radial, Constant(.025f)), 1f / .65f), zero, one);
                    envelope = Op(133, Op(133, envelope, envelope), Op(131, Constant(3), Mul(envelope, 2)));
                    uint amount = Mul(envelope, .9f * strength);
                    var taps = new List<uint>();
                    for (int i = 1; i <= 12; i++) taps.Add(Sample(Constant(.32f * strength * i / 12f)));
                    uint Blend(uint native, uint component)
                    {
                        uint sum = native;
                        foreach (uint tap in taps) sum = Add(sum, Extract(tap, component));
                        return Add(native, Op(133, Op(131, Mul(sum, 1f / 13), native), amount));
                    }
                    red = Blend(cr, 0); green = Blend(cg, 1); blue = Blend(cb, 2);
                }
                uint effect = Id(); F(80, v4, effect, red, green, blue, alpha); F(249, merge);
                F(248, passthrough); F(249, merge); F(248, merge);
                F(245, v4, filtered, effect, active, color, passthrough);
            }
            else if (art)
            {
                uint Clamp(uint value) => Ext(37, one, Ext(40, zero, value));
                uint Luma(uint value) => Ext(40, zero, Add(Add(Mul(Extract(value, 0), .2126f), Mul(Extract(value, 1), .7152f)), Mul(Extract(value, 2), .0722f)));
                uint Shade(uint value) => Op(136, Constant(.32f), Add(Constant(.32f), value));
                uint VectorOp(int op, uint a, uint b) { uint id = Id(); F(op, v4, id, a, b); return id; }
                uint Scale(uint value, uint amount) { uint id = Id(); F(142, v4, id, value, amount); return id; }
                // Query native scene dimensions rather than assuming output resolution
                // equals the game's render scale. Explicit LOD needs no derivatives.
                uint raw = Id(), dimensions = Id(), dimensionsF = Id();
                F(100, image, raw, sceneTexture); F(103, iv2, dimensions, raw, zeroInt); F(111, v2, dimensionsF, dimensions);
                uint sceneW = Extract(dimensionsF, 0), sceneH = Extract(dimensionsF, 1);
                uint pos = Id(); F(61, v4, pos, fragCoord);
                uint fx = Extract(pos, 0), fy = Extract(pos, 1);
                uint Compare(int op, uint a, uint b) { uint id = Id(); F(op, boolean, id, a, b); return id; }
                uint insideX = Compare(167, Compare(190, fx, x0), Compare(184, fx, x1));
                uint insideY = Compare(167, Compare(190, fy, y0), Compare(184, fy, y1));
                uint inside = Compare(167, insideX, insideY), detail = Id(); F(169, f32, detail, inside, one, zero);
                float spacing = kind switch { CameraFilter.Watercolor => 2.5f, CameraFilter.InkWash => 2,
                    CameraFilter.Cartoon => CartoonSampleSpacing, _ => 1.25f };
                uint Sample(float dx, float dy)
                {
                    uint tu = Add(u, Op(136, Constant(dx * spacing), sceneW));
                    uint tv = Add(v, Op(136, Constant(dy * spacing), sceneH));
                    if (kind == CameraFilter.Cartoon)
                    {
                        uint halfU = Op(136, Constant(.5f), sceneW), halfV = Op(136, Constant(.5f), sceneH);
                        tu = Ext(43, tu, halfU, Op(131, one, halfU));
                        tv = Ext(43, tv, halfV, Op(131, one, halfV));
                    }
                    uint at = Id(), tap = Id(); F(80, v2, at, tu, tv); F(88, v4, tap, sceneTexture, at, 2, zero);
                    // Outside the crop use the already blurred center, so a sharp
                    // contour from the source cannot leak through the Gaussian mask.
                    return VectorOp(129, color, Scale(VectorOp(131, tap, color), detail));
                }
                uint north = Sample(0, -1), south = Sample(0, 1), west = Sample(-1, 0), east = Sample(1, 0);
                uint average = Scale(VectorOp(129, VectorOp(129, north, south), VectorOp(129, west, east)), Constant(.25f));
                uint wash = VectorOp(129, Scale(color, Constant(.4f)), Scale(average, Constant(.6f)));
                uint gradient = Add(Ext(4, Op(131, Luma(east), Luma(west))), Ext(4, Op(131, Luma(south), Luma(north))));
                uint edge = Clamp(Op(136, Mul(gradient, 1.35f), Add(luminance, Constant(.25f))));
                uint paper = Op(131, Ext(10, Mul(hash, 43758.5453f)), Constant(.5f));
                uint Quantize(uint value, float levels)
                {
                    uint mapped = Op(136, Ext(40, zero, value), Add(Ext(40, zero, value), Constant(.6f)));
                    return Mul(Ext(8, Add(Mul(mapped, levels), Constant(.5f))), 1 / levels);
                }
                uint red, green, blue;
                if (kind == CameraFilter.Cartoon)
                {
                    // 色块简化先做保边平滑，避免头发/面部、衣服/背景互相染色。
                    // 固定八邻域、无时变噪点；取景、照片和录像共用同一算法。
                    uint Perceptual(uint value)
                    {
                        uint positive = Ext(40, zero, value);
                        return Ext(31, Op(136, positive, Add(one, Mul(positive, .35f))));
                    }
                    uint[] PerceptualRgb(uint value) => new[] { Perceptual(Extract(value, 0)), Perceptual(Extract(value, 1)), Perceptual(Extract(value, 2)) };
                    uint[] center = PerceptualRgb(color);
                    uint weightSum = Constant(2);
                    var smooth = new[] { Mul(cr, 2), Mul(cg, 2), Mul(cb, 2) };
                    uint[] n = PerceptualRgb(north), s = PerceptualRgb(south), w = PerceptualRgb(west), e = PerceptualRgb(east);
                    var neighbors = new[] { north, south, west, east, Sample(-1, -1), Sample(1, -1), Sample(-1, 1), Sample(1, 1) };
                    foreach (uint tap in neighbors)
                    {
                        uint distance = zero;
                        var rgb = PerceptualRgb(tap);
                        for (int c = 0; c < 3; c++)
                        {
                            uint delta = Op(131, rgb[c], center[c]);
                            distance = Add(distance, Op(133, delta, delta));
                        }
                        uint weight = Op(136, one, Add(one, Mul(distance, 32)));
                        weightSum = Add(weightSum, weight);
                        for (int c = 0; c < 3; c++) smooth[c] = Add(smooth[c], Op(133, Extract(tap, (uint)c), weight));
                    }
                    for (int c = 0; c < 3; c++) smooth[c] = Perceptual(Op(136, smooth[c], weightSum));
                    uint tone = Add(Add(Mul(smooth[0], .2126f), Mul(smooth[1], .7152f)), Mul(smooth[2], .0722f));
                    // 明暗统一分层而非逐通道量化，保留原有发色和衣服颜色。
                    // 阶梯边界留柔和过渡，减轻移动时硬色阶的跳变。
                    uint SmoothStep(uint value)
                    {
                        uint x = Clamp(value);
                        return Op(133, Op(133, x, x), Op(131, Constant(3), Mul(x, 2)));
                    }
                    uint stepped = Mul(tone, CartoonLevels), band = Ext(8, stepped);
                    uint transition = SmoothStep(Mul(Op(131, Op(131, stepped, band), Constant(.35f)), 1f / .3f));
                    uint flatTone = Add(Constant(.035f), Mul(Add(band, transition), .965f / CartoonLevels));
                    uint tonalScale = Op(136, flatTone, Ext(40, tone, Constant(.025f)));
                    // 色彩梯度也参与描边，同亮度的不同颜色边界仍可辨认。
                    // 阈值抑制平缓光照上的杂线，线色保留少量局部色相。
                    uint contour = zero;
                    for (int c = 0; c < 3; c++)
                        contour = Ext(40, contour, Add(Ext(4, Op(131, e[c], w[c])), Ext(4, Op(131, s[c], n[c]))));
                    contour = Mul(SmoothStep(Mul(Op(131, contour, Constant(.065f)), 1f / .24f)), .72f);
                    uint Paint(int c)
                    {
                        uint pastel = Add(Mul(smooth[c], .84f), Mul(tone, .16f));
                        uint inked = Op(133, pastel, tonalScale);
                        // 深色面部轻微偏蓝，避免黑成一块；浅色区域保持干净。
                        inked = Add(inked, Mul(Op(131, one, Clamp(flatTone)), c == 2 ? .035f : c == 1 ? .021f : .012f));
                        // 将压平后的感知亮度作为提亮后的场景线性色块，弱化原始
                        // 立体阴影；最终输出编码仍交给游戏的原生色调映射。
                        uint linear = inked;
                        uint line = Add(Mul(linear, .24f), Constant(.012f));
                        return Add(linear, Op(133, Op(131, line, linear), contour));
                    }
                    red = Paint(0); green = Paint(1); blue = Paint(2);
                }
                else if (kind == CameraFilter.Sketch)
                {
                    uint hatch1 = Ext(4, Ext(13, Mul(Add(px, py), .85f)));
                    uint hatch2 = Ext(4, Ext(13, Mul(Op(131, px, py), .72f)));
                    uint shadow = Shade(luminance);
                    uint strokes = Add(Mul(Op(131, one, hatch1), .28f), Op(133, Mul(Op(131, one, hatch2), .20f), shadow));
                    uint graphite = Clamp(Add(Mul(edge, .88f), Op(133, shadow, Add(Constant(.08f), strokes))));
                    uint tone = Add(Op(131, one, Mul(graphite, .94f)), Mul(paper, .016f));
                    red = Mul(tone, 1.02f); green = Mul(tone, 1.0f); blue = Mul(tone, .94f);
                }
                else if (kind == CameraFilter.InkWash)
                {
                    uint ink = Clamp(Add(Mul(Shade(Luma(wash)), .88f), Mul(edge, .48f)));
                    uint tone = Add(Op(131, one, Mul(ink, .96f)), Mul(paper, .022f));
                    red = Mul(tone, 1.015f); green = tone; blue = Mul(tone, .955f);
                }
                else
                {
                    bool watercolor = kind == CameraFilter.Watercolor;
                    uint pigment = Op(131, one, Mul(edge, watercolor ? .16f : .80f));
                    uint Paint(uint value, float gain, float lift)
                    {
                        uint flat = Add(Mul(Quantize(value, watercolor ? 9 : 4), gain), Constant(lift));
                        return Add(Op(133, flat, pigment), Mul(paper, watercolor ? .025f : .014f));
                    }
                    red = Paint(Extract(wash, 0), watercolor ? 1.06f : .91f, watercolor ? .12f : .095f);
                    green = Paint(Extract(wash, 1), watercolor ? 1.02f : .88f, watercolor ? .115f : .08f);
                    blue = Paint(Extract(wash, 2), watercolor ? 1.0f : .75f, watercolor ? .12f : .045f);
                }
                uint Blend(uint native, uint stylized) => Add(native, Mul(Op(131, Ext(40, zero, stylized), native), blendStrength / 100f));
                F(80, v4, filtered, Blend(cr, red), Blend(cg, green), Blend(cb, blue), alpha);
            }
            else
            {
                var look = CameraFilters.Look(kind);
                uint shade = Op(136, one, Add(one, Mul(luminance, 4)));
                uint highlight = Op(131, one, shade);
                uint edge = Ext(40, Constant(1 - 2 * look.Vignette), Op(131, one, Mul(radius, look.Vignette)));
                uint noise = Mul(Op(131, Ext(10, Mul(hash, 43758.5453f)), Constant(.5f)), look.Grain);
                // Compress only the bright linear scene range with a shared
                // luminance shoulder. Preserve color ratios and HDR headroom;
                // the native display/photo tonemapper still owns output encoding.
                uint shoulder = look.HighlightShoulder > 0
                    ? Add(one, Mul(Ext(40, zero, Op(131, luminance, Constant(.65f))), look.HighlightShoulder)) : one;
                var clarityTaps = new List<uint>(); uint clarity = zero;
                if (kind == CameraFilter.Clear)
                {
                    uint raw = Id(), dimensions = Id(), dimensionsF = Id();
                    F(100, image, raw, sceneTexture); F(103, iv2, dimensions, raw, zeroInt); F(111, v2, dimensionsF, dimensions);
                    uint w = Extract(dimensionsF, 0), h = Extract(dimensionsF, 1);
                    foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
                    {
                        uint at = Id(), tap = Id();
                        F(80, v2, at, Add(u, Op(136, Constant(dx), w)), Add(v, Op(136, Constant(dy), h)));
                        F(88, v4, tap, sceneTexture, at, 2, zero); clarityTaps.Add(tap);
                    }
                    // Never recover sharp source edges through the Gaussian mask.
                    uint pos = Id(); F(61, v4, pos, fragCoord);
                    uint fx = Extract(pos, 0), fy = Extract(pos, 1);
                    uint Compare(int op, uint a, uint b) { uint id = Id(); F(op, boolean, id, a, b); return id; }
                    uint inside = Compare(167, Compare(167, Compare(190, fx, x0), Compare(184, fx, x1)),
                        Compare(167, Compare(190, fy, y0), Compare(184, fy, y1)));
                    clarity = Id(); F(169, f32, clarity, inside, Constant(.25f), zero);
                }
                uint Grade(uint native, uint component, float gain, float lift, float shadow, float light)
                {
                    uint detail = native;
                    if (clarityTaps.Count > 0)
                    {
                        uint sum = zero, lo = native, hi = native;
                        foreach (uint tap in clarityTaps)
                        {
                            uint value = Extract(tap, component); sum = Add(sum, value);
                            lo = Ext(37, lo, value); hi = Ext(40, hi, value);
                        }
                        detail = Ext(37, hi, Ext(40, lo, Add(native, Op(133, Op(131, native, Mul(sum, .25f)), clarity))));
                    }
                    uint saturated = Add(luminance, Mul(Op(131, detail, luminance), look.Saturation));
                    uint contrasted = Add(Mul(Op(131, saturated, Constant(.18f)), look.Contrast), Constant(.18f));
                    uint toned = Add(Add(Mul(contrasted, look.Exposure * gain), Constant(lift)),
                        Add(Mul(shade, shadow), Mul(highlight, light)));
                    if (look.HighlightShoulder > 0) toned = Op(136, toned, shoulder);
                    uint graded = Ext(40, zero, Add(Op(133, toned, edge), noise));
                    return Add(native, Mul(Op(131, graded, native), blendStrength / 100f));
                }
                F(80, v4, filtered,
                    Grade(cr, 0, look.Gain.X, look.Lift.X, look.Shadows.X, look.Highlights.X),
                    Grade(cg, 1, look.Gain.Y, look.Lift.Y, look.Shadows.Y, look.Highlights.Y),
                    Grade(cb, 2, look.Gain.Z, look.Lift.Z, look.Shadows.Z, look.Highlights.Z), alpha);
            }
            F(254, filtered); F(56);
            return generatedHelper;
        }
        // 特效先处理场景采样，再进入普通滤镜和专业调色，共享原生照片/录像管线。
        uint effectHelper = BuildFilter(professional.ShootingEffect, professional.EffectStrength);
        uint filterHelper = BuildFilter(filter, filterStrength);
        uint detailHelper = 0;
        if (quality.Enabled && quality.Detail > 0)
        {
            uint sig = Id(); D(33, sig, v4, v4, sampled, v2);
            detailHelper = Id(); uint color = Id(), scene = Id(), coord = Id();
            F(54, v4, detailHelper, 0, sig); F(55, v4, color); F(55, sampled, scene); F(55, v2, coord); F(248, Id());
            uint Extract(uint a, uint c) { uint id = Id(); F(81, f32, id, a, c); return id; }
            uint Op(int op, uint a, uint b) { uint id = Id(); F(op, f32, id, a, b); return id; }
            uint Ext(uint op, uint a, uint b) { uint id = Id(); F(12, f32, id, glsl, op, a, b); return id; }
            uint raw = Id(), detailSize = Id(), sizeF = Id();
            F(100, image, raw, scene); F(103, iv2, detailSize, raw, zeroInt); F(111, v2, sizeF, detailSize);
            uint w = Extract(sizeF, 0), h = Extract(sizeF, 1), u = Extract(coord, 0), v = Extract(coord, 1);
            var taps = new List<uint>();
            foreach (var (dx, dy) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                uint at = Id(), tap = Id();
                F(80, v2, at, Op(129, u, Op(136, Constant(dx), w)), Op(129, v, Op(136, Constant(dy), h)));
                F(88, v4, tap, scene, at, 2, zero); taps.Add(tap);
            }
            uint Channel(uint c)
            {
                uint center = Extract(color, c), sum = zero, lo = center, hi = center;
                foreach (uint tap in taps) { uint value = Extract(tap, c); sum = Op(129, sum, value); lo = Ext(37, lo, value); hi = Ext(40, hi, value); }
                uint average = Op(133, sum, Constant(.25f));
                uint sharp = Op(129, center, Op(133, Op(131, center, average), Constant(quality.Detail / 100f)));
                // Bound enhancement to the local range; flat areas stay exact,
                // strong edges cannot acquire bright or negative ringing.
                return Ext(40, zero, Ext(37, hi, Ext(40, lo, sharp)));
            }
            uint resultColor = Id(); F(80, v4, resultColor, Channel(0), Channel(1), Channel(2), Extract(color, 3));
            F(254, resultColor); F(56);
        }
        uint professionalHelper = 0;
        if (professional.PhotoAdjustments || professional.Guides != CameraGuides.None)
        {
            uint sig = Id(); D(33, sig, v4, v4, sampled, v2);
            professionalHelper = Id(); uint color = Id(), scene = Id(), coord = Id();
            F(54, v4, professionalHelper, 0, sig); F(55, v4, color); F(55, sampled, scene); F(55, v2, coord); F(248, Id());
            uint Extract(uint a, uint c) { uint id = Id(); F(81, f32, id, a, c); return id; }
            uint Op(int op, uint a, uint b) { uint id = Id(); F(op, f32, id, a, b); return id; }
            uint Ext(uint op, params uint[] args) { uint id = Id(); F(12, new[] { f32, id, glsl, op }.Concat(args).ToArray()); return id; }
            uint Mul(uint a, float b) => Op(133, a, Constant(b));
            uint Add(uint a, uint b) => Op(129, a, b);
            uint Luma(uint a) => Add(Add(Mul(Extract(a, 0), .2126f), Mul(Extract(a, 1), .7152f)), Mul(Extract(a, 2), .0722f));
            uint gain = Constant(professional.ExposureGain);
            if (professional.Metering != CameraMetering.Manual)
            {
                // Fixed scene-only samples give all pixels the same exposure.
                // Sampling uses the selected crop and never includes native HUD.
                uint total = zero; float meterWeight = 0;
                int count = 3;
                var meter = meteringCrop ?? crop;
                float span = professional.Metering == CameraMetering.Spot ? .06f : .9f;
                for (int j = 0; j < count; j++) for (int i = 0; i < count; i++)
                {
                    float dx = (i / (float)(count - 1) - .5f) * span;
                    float dy = (j / (float)(count - 1) - .5f) * span;
                    float weight = professional.Metering == CameraMetering.CenterWeighted ? 1 / (1 + 24 * (dx * dx + dy * dy)) : 1;
                    uint at = Id(), tap = Id(); D(44, v2, at,
                        Constant((meter.X + meter.Width * (.5f + dx)) / width),
                        Constant((meter.Y + meter.Height * (.5f + dy)) / height));
                    F(88, v4, tap, scene, at, 2, zero);
                    total = Add(total, Mul(Ext(40, zero, Luma(tap)), weight)); meterWeight += weight;
                }
                uint mean = Ext(40, Constant(.0001f), Mul(total, 1 / meterWeight));
                uint auto = Ext(37, Constant(8), Ext(40, Constant(.125f), Op(136, Constant(.18f), mean)));
                gain = Op(133, gain, auto);
            }
            var wb = professional.WhiteBalance;
            uint red = Ext(40, zero, Op(133, Mul(Extract(color, 0), wb.X), gain));
            uint green = Ext(40, zero, Op(133, Mul(Extract(color, 1), wb.Y), gain));
            uint blue = Ext(40, zero, Op(133, Mul(Extract(color, 2), wb.Z), gain));
            if (professional.Contrast != 0)
            {
                uint Contrast(uint channel) => Ext(40, zero, Add(Mul(Op(131, channel, Constant(.18f)), professional.ContrastGain), Constant(.18f)));
                red = Contrast(red); green = Contrast(green); blue = Contrast(blue);
            }
            if (professional.HasHsl)
            {
                uint Select(uint condition, uint yes, uint no)
                { uint id = Id(); F(169, f32, id, condition, yes, no); return id; }
                uint AtLeast(uint a, uint b) { uint id = Id(); F(190, boolean, id, a, b); return id; }
                uint Clamp(uint a) => Ext(37, one, Ext(40, zero, a));
                // Work in scene-linear HSL before curves. Normalize HDR colors
                // together, then restore their headroom instead of clipping to SDR.
                uint headroom = Ext(40, one, Ext(40, red, Ext(40, green, blue)));
                uint hr = Op(136, red, headroom), hg = Op(136, green, headroom), hb = Op(136, blue, headroom);
                uint high = Ext(40, hr, Ext(40, hg, hb)), low = Ext(37, hr, Ext(37, hg, hb));
                uint delta = Op(131, high, low), safeDelta = Ext(40, Constant(.000001f), delta);
                uint lightness = Mul(Add(high, low), .5f);
                uint saturation = Op(136, delta, Ext(40, Constant(.000001f), Op(131, one, Ext(4, Op(131, Mul(lightness, 2), one)))));
                uint sector = Select(AtLeast(hr, high), Op(136, Op(131, hg, hb), safeDelta),
                    Select(AtLeast(hg, high), Add(Constant(2), Op(136, Op(131, hb, hr), safeDelta)),
                        Add(Constant(4), Op(136, Op(131, hr, hg), safeDelta))));
                uint hue = Ext(10, Add(Mul(sector, 1f / 6), Constant(professional.HueDegrees / 360f)));
                uint Adjust(uint value, int amount) => amount > 0
                    ? Add(value, Mul(Op(131, one, value), amount / 100f)) : Mul(value, 1 + amount / 100f);
                // Raising saturation must not invent a hue in neutral pixels.
                saturation = Select(AtLeast(delta, Constant(.000001f)), Clamp(Adjust(saturation, professional.HslSaturation)), zero);
                lightness = Clamp(Adjust(lightness, professional.HslLightness));
                uint chroma = Op(133, Op(131, one, Ext(4, Op(131, Mul(lightness, 2), one))), saturation);
                uint baseLight = Op(131, lightness, Mul(chroma, .5f));
                uint Channel(float offset)
                {
                    uint shape = Clamp(Op(131, Ext(4, Op(131, Mul(Ext(10, Add(hue, Constant(offset))), 6), Constant(3))), one));
                    return Op(133, Clamp(Add(baseLight, Op(133, chroma, shape))), headroom);
                }
                red = Channel(0); green = Channel(2f / 3); blue = Channel(1f / 3);
            }
            uint Curve(uint channel, CameraToneCurve curve)
            {
                if (curve.IsIdentity) return channel;
                uint x = Ext(37, one, channel), mapped = zero;
                foreach (var segment in curve.Segments())
                {
                    uint t = Ext(37, one, Ext(40, zero, Mul(Op(131, x, Constant(segment.X)), 1 / segment.Width)));
                    uint value = Add(Op(133, Add(Op(133, Add(Mul(t, segment.A), Constant(segment.B)), t), Constant(segment.C)), t), Constant(segment.D));
                    uint select = Id(), nextValue = Id(); F(190, boolean, select, x, Constant(segment.X));
                    F(169, f32, nextValue, select, value, mapped); mapped = nextValue;
                }
                // Preserve HDR headroom above the curve's white point.
                return Add(Ext(37, one, Ext(40, zero, mapped)), Ext(40, zero, Op(131, channel, one)));
            }
            red = Curve(Curve(red, professional.MasterCurve), professional.RedCurve);
            green = Curve(Curve(green, professional.MasterCurve), professional.GreenCurve);
            blue = Curve(Curve(blue, professional.MasterCurve), professional.BlueCurve);
            if (professional.Guides != CameraGuides.None)
            {
                uint pos = Id(); F(61, v4, pos, fragCoord);
                uint fx = Extract(pos, 0), fy = Extract(pos, 1), distance = Constant(1e6f);
                void Line(uint axis, float at) => distance = Ext(37, distance, Ext(4, Op(131, axis, Constant(at))));
                float[] fractions = professional.Guides switch
                {
                    CameraGuides.Thirds => new[] { 1f / 3, 2f / 3 },
                    CameraGuides.Golden => new[] { .381966f, .618034f },
                    _ => new[] { .5f }
                };
                foreach (float fraction in fractions) { Line(fx, crop.X + crop.Width * fraction); Line(fy, crop.Y + crop.Height * fraction); }
                uint Compare(int op, uint a, uint b) { uint id = Id(); F(op, boolean, id, a, b); return id; }
                uint insideX = Compare(167, Compare(190, fx, x0), Compare(184, fx, x1));
                uint insideY = Compare(167, Compare(190, fy, y0), Compare(184, fy, y1));
                uint line = Compare(167, Compare(167, insideX, insideY), Compare(184, distance, Constant(.85f)));
                uint amount = Id(); F(169, f32, amount, line, Constant(.75f), zero);
                uint Guide(uint channel) => Add(channel, Op(133, Op(131, Constant(1.2f), channel), amount));
                red = Guide(red); green = Guide(green); blue = Guide(blue);
            }
            uint resultColor = Id(); F(80, v4, resultColor, red, green, blue, Extract(color, 3)); F(254, resultColor); F(56);
        }
        uint markerHelper = 0, markerDepthTexture = 0, markerUniform = 0;
        if (marker != null)
        {
            if (!marker.SeeThrough)
            {
                // u_hdr (binding 3) comes from CompositeHDR, whose output alpha
                // is always 1. Native chromatic aberration reads depth instead
                // from u_ldr (binding 5). Sample that verified float texture
                // independently; never infer depth from the displayed color.
                markerDepthTexture = bindings.Single(p => p.Value == 5 && sets.GetValueOrDefault(p.Key) == 1).Key;
                uint pointer = instructions.Single(i => i.Op == 59 && i.A[1] == markerDepthTexture).A[0];
                if (!instructions.Any(i => i.Op == 32 && i.A.SequenceEqual(new[] { pointer, 0u, sampled })))
                    throw new InvalidDataException("空间标记深度纹理布局未通过校验");
            }
            // The verified native vertex shader constructs world rays from these
            // PerFrameUniforms members. Reuse that same camera basis and eye;
            // no optical-center assumption, fixed pixel size, or CPU pose polling.
            uint frame = bindings.Single(p => p.Value == 2 && sets.GetValueOrDefault(p.Key) == 1).Key;
            uint framePointer = instructions.Single(i => i.Op == 59 && i.A[1] == frame).A[0];
            uint frameType = instructions.Single(i => i.Op == 32 && i.A[0] == framePointer).A[2];
            foreach (var (member, memberOffset) in new[] { (17u, 608u), (34u, 736u), (36u, 768u), (38u, 800u) })
                if (!instructions.Any(i => i.Op == 72 && i.A.SequenceEqual(new[] { frameType, member, 35u, memberOffset })))
                    throw new InvalidDataException("空间标记相机投影布局未通过校验");
            uint uniformFloat = instructions.FirstOrDefault(i => i.Op == 32 && i.A[1] == 2 && i.A[2] == f32)?.A[0] ?? 0;
            if (uniformFloat == 0) { uniformFloat = Id(); D(32, uniformFloat, 2, f32); }
            if(marker.Dynamic){
                if(sets.Values.Any(set=>set>1))throw new InvalidDataException("空间标记描述符布局未通过校验");
                uint block=Id(),pointer=Id();markerUniform=Id();
                if(marker.RouteVisuals){
                    uint count=Id(),array=Id();D(43,sint,count,384);D(28,array,v4,count);D(30,block,v4,v4,array);
                    annotations.Add(new(71,new[]{array,6u,16u}));
                    annotations.Add(new(72,new[]{block,1u,35u,16u}));annotations.Add(new(72,new[]{block,2u,35u,32u}));
                }else D(30,block,v4);
                D(32,pointer,2,block);D(59,pointer,markerUniform,2);
                annotations.Add(new(71,new[]{block,2u}));annotations.Add(new(72,new[]{block,0u,35u,0u}));
                annotations.Add(new(71,new[]{markerUniform,34u,2u}));annotations.Add(new(71,new[]{markerUniform,33u,0u}));
            }
            uint Integer(uint value) { uint id = Id(); D(43, sint, id, value); return id; }
            uint markerSignature = Id(); D(33, markerSignature, v4, v4, f32, v2);
            markerHelper = Id(); uint color = Id(), sceneDepth = Id(), sceneCoord = Id();
            F(54, v4, markerHelper, 0, markerSignature); F(55, v4, color); F(55, f32, sceneDepth); F(55, v2, sceneCoord); F(248, Id());
            uint lineIndex=0,lineNearest=0,lineKind=0,lineCandidate=0,lineMaterial=0,lineStep=0;
            if(marker.RouteVisuals){
                uint intPointer=Id(),floatPointer=Id();D(32,intPointer,7,sint);D(32,floatPointer,7,f32);
                lineIndex=Id();lineNearest=Id();lineKind=Id();lineCandidate=Id();lineMaterial=Id();lineStep=Id();
                F(59,intPointer,lineIndex,7);F(59,floatPointer,lineNearest,7);F(59,floatPointer,lineKind,7);
                F(59,floatPointer,lineCandidate,7);F(59,floatPointer,lineMaterial,7);F(59,intPointer,lineStep,7);
            }
            uint Extract(uint value, uint component) { uint id = Id(); F(81, f32, id, value, component); return id; }
            uint Op(int op, uint a, uint b) { uint id = Id(); F(op, f32, id, a, b); return id; }
            uint Ext(uint operation, params uint[] args) { uint id = Id(); F(12, new[] { f32, id, glsl, operation }.Concat(args).ToArray()); return id; }
            uint Compare(int op, uint a, uint b) { uint id = Id(); F(op, boolean, id, a, b); return id; }
            uint And(uint a, uint b) => Compare(167, a, b);
            uint Load(uint member, uint component)
            {
                uint pointer = Id(), value = Id(); F(65, uniformFloat, pointer, frame, Integer(member), Integer(component));
                F(61, f32, value, pointer); return value;
            }
            uint Dot(uint[] a, uint[] b) => Op(129, Op(129, Op(133, a[0], b[0]), Op(133, a[1], b[1])), Op(133, a[2], b[2]));
            // Native tonemapping transforms scene UVs for the lens and samples
            // several offsets for chromatic aberration. Output FragCoord is not
            // that scene ray: using it makes geometry slide relative to the
            // sampled world. Reconstruct from the exact UV of this color/depth
            // tap, so every native lens path projects the same immutable XYZ.
            uint u = Extract(sceneCoord, 0), v = Extract(sceneCoord, 1);
            var ray = new uint[3]; var forward = new uint[3]; var offset = new uint[3]; float[] target = { marker.X, marker.Y, marker.Z };
            for (uint i = 0; i < 3; i++)
            {
                uint origin = Load(38, i), planeU = Load(34, i), planeV = Load(36, i);
                ray[i] = Op(129, origin, Op(129, Op(133, planeU, u), Op(133, planeV, v)));
                forward[i] = Op(129, origin, Op(133, Op(129, planeU, planeV), Constant(.5f)));
                uint world=Constant(target[i]);
                if(markerUniform!=0){uint pointer=Id();world=Id();F(65,uniformFloat,pointer,markerUniform,Integer(0),Integer(i));F(61,f32,world,pointer);}
                offset[i] = Op(131, Load(17, i), world);
            }
            uint invLength = Ext(32, Ext(40, Dot(ray, ray), Constant(.00000001f)));
            for (int i = 0; i < 3; i++) ray[i] = Op(133, ray[i], invLength);
            // Analytic world sphere, radius 0.30 game units. Orthogonal rings
            // lie in world XY/XZ/YZ, so orbiting changes their perspective.
            uint bRay = Dot(offset, ray), cRay = Op(131, Dot(offset, offset), Constant(.09f));
            uint discriminant = Op(131, Op(133, bRay, bRay), cRay);
            uint distance = Op(131, Op(131, zero, bRay), Ext(31, Ext(40, discriminant, zero)));
            uint hit = And(Compare(190, discriminant, zero), Compare(190, distance, zero));
            if (!marker.SeeThrough)
            {
                // Verified FogUpsample variants write linear view depth / 1000
                // into u_ldr alpha. u_hdr alpha is not depth. Sample the raw
                // u_ldr texture before Gaussian, sharpening or grading.
                uint inverseForward = Ext(32, Ext(40, Dot(forward, forward), Constant(.00000001f)));
                for (int i = 0; i < 3; i++) forward[i] = Op(133, forward[i], inverseForward);
                uint viewDepth = Op(133, distance, Dot(ray, forward));
                uint bias = Op(129, Constant(.01f), Op(133, viewDepth, Constant(.0006f)));
                uint limit = Op(129, Op(133, sceneDepth, Constant(1000)), bias);
                hit = And(hit, And(Compare(190, sceneDepth, zero), Compare(190, limit, viewDepth)));
            }
            var normal = new uint[3];
            for (int i = 0; i < 3; i++) normal[i] = Op(136, Op(129, offset[i], Op(133, ray[i], distance)), Constant(.30f));
            var rings = normal.Select(n => Compare(184, Ext(4, n), Constant(.075f))).ToArray();
            uint shade = Op(129, Constant(.275f), Op(133, Constant(.35f), Ext(40, zero, Op(131, zero, normal[1]))));
            float[] tint = { .18f, .85f, 1.2f };
            uint Paint(int channel)
            {
                uint baseColor = Extract(color, (uint)channel), ringColor = zero;
                if(!marker.ShowTarget)return baseColor;
                for (int axis = 0; axis < 3; axis++)
                {
                    uint addition = Id(); F(169, f32, addition, rings[axis], Constant(axis == channel ? 2.375f : .15f), zero);
                    ringColor = Op(129, ringColor, addition);
                }
                uint sphere = Op(129, Op(133, baseColor, Constant(.45f)), Op(129, Op(133, shade, Constant(tint[channel])), ringColor));
                uint painted = Id(); F(169, f32, painted, hit, sphere, baseColor); return painted;
            }
            uint resultColor = Id();
            uint[] paintedChannels={Paint(0),Paint(1),Paint(2)};
            if(marker.RouteVisuals){
                // One bounded loop, fixed shader/uniform layout. Editing geometry
                // never allocates or compiles another pipeline.
                uint Uniform(uint member,uint component,uint? element=null){
                    uint pointer=Id(),value=Id();
                    if(element.HasValue)F(65,uniformFloat,pointer,markerUniform,Integer(member),element.Value,Integer(component));
                    else F(65,uniformFloat,pointer,markerUniform,Integer(member),Integer(component));
                    F(61,f32,value,pointer);return value;
                }
                uint Read(uint type,uint pointer){uint value=Id();F(61,type,value,pointer);return value;}
                uint Select(uint condition,uint yes,uint no){uint value=Id();F(169,f32,value,condition,yes,no);return value;}
                uint IntOp(int op,uint a,uint b){uint value=Id();F(op,sint,value,a,b);return value;}
                uint[] eye={Load(17,0),Load(17,1),Load(17,2)};
                uint forwardInv=Ext(32,Ext(40,Dot(forward,forward),Constant(.00000001f)));
                var unitForward=forward.Select(n=>Op(133,n,forwardInv)).ToArray();
                uint viewRay=Dot(ray,unitForward),countFloat=Uniform(1,0),count=Id();F(110,sint,count,countFloat);
                F(62,lineIndex,Integer(0));F(62,lineNearest,Constant(1e20f));F(62,lineKind,zero);
                uint headerLabel=Id(),conditionLabel=Id(),bodyLabel=Id(),continueLabel=Id(),endLabel=Id();
                F(249,headerLabel);F(248,headerLabel);F(246,endLabel,continueLabel,0);F(249,conditionLabel);F(248,conditionLabel);
                uint index=Read(sint,lineIndex),within=Id();F(177,boolean,within,index,count);F(250,within,bodyLabel,endLabel);F(248,bodyLabel);
                uint aIndex=IntOp(132,index,Integer(2)),bIndex=IntOp(128,aIndex,Integer(1));
                var a=new uint[3];var segment=new uint[3];
                for(uint i=0;i<3;i++){
                    uint worldA=Uniform(2,i,aIndex),worldB=Uniform(2,i,bIndex);
                    a[i]=Op(131,worldA,eye[i]);segment[i]=Op(131,worldB,worldA);
                }
                uint kind=Uniform(2,3,aIndex);
                F(62,lineStep,Integer(1));F(62,lineMaterial,kind);
                uint modelLabel=Id(),segmentLabel=Id(),shapeMerge=Id();
                uint isModel=Compare(180,kind,Constant(CameraStationModel.ModelKind));
                F(247,shapeMerge,0);F(250,isModel,modelLabel,segmentLabel);
                F(248,modelLabel);
                // An oriented box body and a capped coaxial cylinder. Two
                // records per model retain the existing 192-record/8 KB ABI.
                uint basisA=IntOp(128,aIndex,Integer(2)),basisB=IntOp(128,basisA,Integer(1));
                uint[] modelForward=new uint[3],modelRight=new uint[3],modelUp=new uint[3];
                for(uint i=0;i<3;i++){
                    modelForward[i]=Uniform(2,i,bIndex);modelRight[i]=Uniform(2,i,basisA);modelUp[i]=Uniform(2,i,basisB);
                }
                uint[] origin=new uint[3];
                for(int i=0;i<3;i++)origin[i]=Op(131,zero,Dot(a,i==0?modelRight:i==1?modelUp:modelForward));
                uint[] direction={Dot(ray,modelRight),Dot(ray,modelUp),Dot(ray,modelForward)};
                uint SafeDiv(uint value,uint divisor)=>Op(136,value,Select(Compare(186,Ext(4,divisor),Constant(.000001f)),divisor,
                    Select(Compare(184,divisor,zero),Constant(-.000001f),Constant(.000001f))));
                uint near=Constant(-1e20f),far=Constant(1e20f);
                const float modelScale=CameraStationModel.GameScale;
                const float halfDepth=CameraStationModel.HalfDepth*modelScale;
                const float lensRadius=CameraStationModel.LensRadius*modelScale;
                const float lensLength=CameraStationModel.LensLength*modelScale;
                float[] half={CameraStationModel.HalfWidth*modelScale,CameraStationModel.HalfHeight*modelScale,halfDepth};
                for(int i=0;i<3;i++){
                    uint enter=SafeDiv(Op(131,Constant(-half[i]),origin[i]),direction[i]);
                    uint leave=SafeDiv(Op(131,Constant(half[i]),origin[i]),direction[i]);
                    near=Ext(40,near,Ext(37,enter,leave));far=Ext(37,far,Ext(40,enter,leave));
                }
                uint boxDistance=Select(Compare(186,near,Constant(.00001f)),near,far);
                uint boxHit=And(Compare(190,far,Ext(40,near,zero)),Compare(186,boxDistance,Constant(.00001f)));
                uint modelDistance=Select(boxHit,boxDistance,Constant(1e20f));
                uint lensDistance=Constant(1e20f),lensSquared=Constant(lensRadius*lensRadius);
                uint aa=Op(129,Op(133,direction[0],direction[0]),Op(133,direction[1],direction[1]));
                uint bb=Op(129,Op(133,origin[0],direction[0]),Op(133,origin[1],direction[1]));
                uint cc=Op(131,Op(129,Op(133,origin[0],origin[0]),Op(133,origin[1],origin[1])),lensSquared);
                uint lensDiscriminant=Op(131,Op(133,bb,bb),Op(133,aa,cc));
                uint root=Ext(31,Ext(40,lensDiscriminant,zero));
                foreach(int sign in new[]{-1,1}){
                    uint sideDistance=Op(136,Op(129,Op(131,zero,bb),Op(133,Constant(sign),root)),Ext(40,aa,Constant(.00000001f)));
                    uint z=Op(129,origin[2],Op(133,sideDistance,direction[2]));
                    uint valid=And(Compare(190,lensDiscriminant,zero),And(Compare(186,aa,Constant(.00000001f)),Compare(186,sideDistance,Constant(.00001f))));
                    valid=And(valid,And(Compare(190,z,Constant(halfDepth)),Compare(188,z,Constant(halfDepth+lensLength))));
                    lensDistance=Ext(37,lensDistance,Select(valid,sideDistance,Constant(1e20f)));
                }
                foreach(float cap in new[]{halfDepth,halfDepth+lensLength}){
                    uint capDistance=SafeDiv(Op(131,Constant(cap),origin[2]),direction[2]);
                    uint capX=Op(129,origin[0],Op(133,capDistance,direction[0])),capY=Op(129,origin[1],Op(133,capDistance,direction[1]));
                    uint valid=And(Compare(186,capDistance,Constant(.00001f)),And(Compare(186,Ext(4,direction[2]),Constant(.000001f)),Compare(188,Op(129,Op(133,capX,capX),Op(133,capY,capY)),lensSquared)));
                    lensDistance=Ext(37,lensDistance,Select(valid,capDistance,Constant(1e20f)));
                }
                // Hide a station enclosing the active viewpoint; its solid
                // body must never cover the whole screen when entering it.
                F(62,lineCandidate,Select(Compare(186,Dot(a,a),Constant(.85f*.85f*modelScale*modelScale)),Ext(37,modelDistance,lensDistance),Constant(1e20f)));
                // Distinct body/lens values produce a legible shaded solid.
                uint bodyShade=Op(129,Constant(3),Op(133,Ext(4,direction[1]),Constant(.35f)));
                F(62,lineMaterial,Select(Compare(184,lensDistance,modelDistance),Constant(4),bodyShade));
                F(62,lineStep,Integer(2));F(249,shapeMerge);
                F(248,segmentLabel);
                uint ar=Dot(a,ray),sr=Dot(segment,ray),ss=Dot(segment,segment),sa=Dot(segment,a);
                uint denominator=Ext(40,Op(131,ss,Op(133,sr,sr)),Constant(.00000001f));
                uint along=Ext(43,Op(136,Op(131,Op(133,sr,ar),sa),denominator),zero,one);
                uint segmentDistance=Op(129,ar,Op(133,sr,along));
                var delta=new uint[3];for(int i=0;i<3;i++)delta[i]=Op(131,Op(131,Op(133,ray[i],segmentDistance),a[i]),Op(133,segment[i],along));
                uint radius=Constant(.045f);
                uint segmentHit=And(Compare(186,segmentDistance,zero),Compare(184,Dot(delta,delta),Op(133,radius,radius)));
                F(62,lineCandidate,Select(segmentHit,segmentDistance,Constant(1e20f)));F(249,shapeMerge);F(248,shapeMerge);
                uint rayDistance=Read(f32,lineCandidate);
                uint lineHit=And(Compare(186,rayDistance,zero),Compare(184,rayDistance,Constant(1e19f)));
                if(!marker.SeeThrough){
                    uint depth=Op(133,rayDistance,viewRay),limit=Op(129,Op(133,sceneDepth,Constant(1000)),Constant(.035f));
                    lineHit=And(lineHit,And(Compare(186,sceneDepth,zero),Compare(190,limit,depth)));
                }
                uint previous=Read(f32,lineNearest),nearer=And(lineHit,Compare(184,rayDistance,previous));
                F(62,lineNearest,Select(nearer,rayDistance,previous));F(62,lineKind,Select(nearer,Read(f32,lineMaterial),Read(f32,lineKind)));
                F(249,continueLabel);F(248,continueLabel);F(62,lineIndex,IntOp(128,index,Read(sint,lineStep)));F(249,headerLabel);F(248,endLabel);
                uint visible=Compare(184,Read(f32,lineNearest),Constant(1e19f)),selectedKind=Read(f32,lineKind);
                float[][] colors={new[]{.15f,1.5f,2.1f},new[]{1.8f,1.2f,.2f},new[]{2.0f,.45f,.12f}};
                for(int i=0;i<3;i++){
                    uint lineTint=Select(Compare(184,selectedKind,Constant(.5f)),Constant(colors[0][i]),
                        Select(Compare(184,selectedKind,Constant(1.5f)),Constant(colors[1][i]),Constant(colors[2][i])));
                    uint modelTint=Select(Compare(186,selectedKind,Constant(3.5f)),Constant(new[]{.10f,.16f,.20f}[i]),
                        Op(129,Constant(new[]{.32f,.47f,.56f}[i]),Op(133,Op(131,selectedKind,Constant(3)),Constant(.8f))));
                    uint painted=Select(Compare(186,selectedKind,Constant(2.5f)),modelTint,Op(129,Op(133,paintedChannels[i],Constant(.2f)),lineTint));
                    paintedChannels[i]=Select(visible,painted,paintedChannels[i]);
                }
            }
            F(80, v4, resultColor, paintedChannels[0], paintedChannels[1], paintedChannels[2], Extract(color, 3));
            F(254, resultColor); F(56);
        }
        var output = new List<Instruction>(); int replaced = 0;
        foreach (var ins in instructions)
        {
            if (ins.Op == 15 && (addedPosition || markerUniform!=0))
            { output.Add(new(15, ins.A.Concat(addedPosition?new[]{fragCoord}:Array.Empty<uint>()).Concat(markerUniform!=0?new[]{markerUniform}:Array.Empty<uint>()).ToArray())); continue; }
            if (ins.Op is 87 or 88 && roots.TryGetValue(ins.A[2], out uint root)
                && sets.GetValueOrDefault(root) == 1 && bindings.TryGetValue(root, out uint binding) && binding is 3 or 5)
            {
                if (ins.A[0] != v4 || ins.Op == 87 && ins.A.Length != 4
                    || ins.Op == 88 && (ins.A.Length != 6 || ins.A[4] != 2))
                    throw new InvalidDataException("场景采样指令未支持");
                var a = (uint[])ins.A.Clone(); uint sample = Id(); a[1] = sample;
                // Keep the original implicit sample outside the divergent branch,
                // so its derivatives and the center pixels are exactly native.
                output.Add(new(ins.Op, a));
                uint detailed = sample;
                if (detailHelper != 0 && binding == 3)
                { detailed = Id(); output.Add(new(57, new[] { v4, detailed, detailHelper, sample, ins.A[2], ins.A[3] })); }
                uint masked = binding == 3 && (effectHelper != 0 || filterHelper != 0 || professionalHelper != 0 || markerHelper != 0) ? Id() : ins.A[1];
                output.Add(new(57, new[] { v4, masked, helper, detailed, ins.A[2], ins.A[3] }));
                uint graded = masked;
                if (effectHelper != 0 && binding == 3)
                {
                    graded = filterHelper != 0 || professionalHelper != 0 || markerHelper != 0 ? Id() : ins.A[1];
                    output.Add(new(57, new[] { v4, graded, effectHelper, masked, ins.A[2], ins.A[3] }));
                }
                if (filterHelper != 0 && binding == 3)
                {
                    uint effectColor = graded;
                    graded = professionalHelper != 0 || markerHelper != 0 ? Id() : ins.A[1];
                    output.Add(new(57, CameraFilters.IsSpatial(filter)
                        ? new[] { v4, graded, filterHelper, effectColor, ins.A[2], ins.A[3] }
                        : new[] { v4, graded, filterHelper, effectColor, ins.A[3] }));
                }
                if (professionalHelper != 0 && binding == 3)
                {
                    uint adjusted = markerHelper != 0 ? Id() : ins.A[1];
                    output.Add(new(57, new[] { v4, adjusted, professionalHelper, graded, ins.A[2], ins.A[3] }));
                    graded = adjusted;
                }
                if (markerHelper != 0 && binding == 3)
                {
                    uint depth = zero;
                    if (markerDepthTexture != 0)
                    {
                        uint texture = Id(), depthSample = Id(); depth = Id();
                        output.Add(new(61, new[] { sampled, texture, markerDepthTexture }));
                        output.Add(new(88, new[] { v4, depthSample, texture, ins.A[3], 2u, zero }));
                        output.Add(new(81, new[] { f32, depth, depthSample, 3u }));
                    }
                    output.Add(new(57, new[] { v4, ins.A[1], markerHelper, graded, depth, ins.A[3] }));
                }
                replaced++;
            }
            else output.Add(ins);
        }
        if (replaced != 8) throw new InvalidDataException("场景采样布局与验证版本不符");
        int firstFunction = output.FindIndex(i => i.Op == 54);
        output.InsertRange(firstFunction, declarations); output.AddRange(functions); header[3] = next;
        if (annotations.Count != 0) output.InsertRange(output.FindIndex(i => i.Op is >= 19 and <= 39), annotations);
        // SPIR-V 标准调试元数据：让 ReShade 在原生拍摄管线被本程序调色/裁切后仍能
        // 识别它对应的已校验源文件。不会改变着色器执行或资源接口。
        string identity = "SkyCamera.SourceSHA256=" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
        byte[] identityBytes = System.Text.Encoding.ASCII.GetBytes(identity + "\0");
        Array.Resize(ref identityBytes, (identityBytes.Length + 3) & ~3);
        var identityWords = new uint[identityBytes.Length / 4]; Buffer.BlockCopy(identityBytes, 0, identityWords, 0, identityBytes.Length);
        int debugEnd = output.FindIndex(i => i.Op == 71 || i.Op is >= 19 and <= 39);
        output.Insert(debugEnd, new(330, identityWords));
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
        foreach (uint word in header) writer.Write(word);
        foreach (var ins in output) { writer.Write((uint)((ins.A.Length + 1) << 16) | (uint)ins.Op); foreach (uint word in ins.A) writer.Write(word); }
        return stream.ToArray();
    }
}
