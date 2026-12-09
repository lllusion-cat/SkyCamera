#pragma once
#include <cstdint>
#include <iterator>
namespace sky_reshade {
// 屏幕与拍摄严格共用以下执行顺序，不能把未选预设的着色器套进成片。
struct preset_effect {const char *file,*technique;};
inline constexpr preset_effect style_effects[]={
    {"LumaSharpen.fx","LumaSharpen"},{"FakeHDR.fx","HDR"},
    {"Technicolor2.fx","Technicolor2"},{"Vibrance.fx","Vibrance"},
    {"LiftGammaGain.fx","LiftGammaGain"},{"Tonemap.fx","Tonemap"},
    {"Levels.fx","Levels"},{"Curves.fx","Curves"},
    {"qUINT_bloom.fx","Bloom"},{"FilmGrain.fx","FilmGrain"},
    {"Monochrome.fx","Monochrome"},{"Vignette.fx","Vignette"}
};
inline constexpr uint32_t base_style_mask=(1u<<0)|(1u<<5)|(1u<<7)|(1u<<8)|(1u<<9);
inline constexpr const wchar_t *preset_names[]={L"Clear.ini",L"Dream.ini",L"Cinema.ini",L"HighContrast.ini",L"Cyberpunk.ini",L"Competitive.ini",L"Monochrome.ini"};
inline constexpr uint32_t style_masks[]={base_style_mask,base_style_mask,base_style_mask,
    base_style_mask|(1u<<4)|(1u<<6),
    base_style_mask|(1u<<2)|(1u<<3)|(1u<<4),
    base_style_mask|(1u<<1)|(1u<<2)|(1u<<6),
    base_style_mask|(1u<<6)|(1u<<10)|(1u<<11)};
static_assert(std::size(preset_names)==std::size(style_masks));
}
