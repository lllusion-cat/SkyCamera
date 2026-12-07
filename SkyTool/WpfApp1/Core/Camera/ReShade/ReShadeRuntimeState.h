#pragma once
#include <reshade.hpp>
#include <vector>
#include <string>
#include <memory>

// 按效果/变量名称保存，不把 reload 后失效的 ReShade handle 当成稳定身份。
struct runtime_snapshot {
    using runtime = reshade::api::effect_runtime;
    struct uniform {
        std::string effect, name;
        reshade::api::format type;
        std::vector<float> floats;
        std::vector<int32_t> ints;
        std::vector<uint32_t> uints;
    };
    struct technique { std::string effect, name; bool enabled; };
    std::vector<uniform> uniforms;
    std::vector<technique> techniques;
    void capture(runtime *r) {
        uniforms.clear(); techniques.clear();
        r->enumerate_uniform_variables(nullptr, [this](runtime *rt, auto handle) {
            char effect[1024]{}, name[1024]{};
            rt->get_uniform_variable_effect_name(handle, effect); rt->get_uniform_variable_name(handle, name);
            uniform u{effect, name};
            uint32_t rows = 0, cols = 0, arrays = 0;
            rt->get_uniform_variable_type(handle, &u.type, &rows, &cols, &arrays);
            size_t count = size_t(rows) * cols * (arrays ? arrays : 1);
            if (!count || count > 4096) return;
            switch (u.type) {
            case reshade::api::format::r32_float:
                u.floats.resize(count); rt->get_uniform_value_float(handle, u.floats.data(), count); break;
            case reshade::api::format::r32_sint:
                u.ints.resize(count); rt->get_uniform_value_int(handle, u.ints.data(), count); break;
            case reshade::api::format::r32_uint:
                u.uints.resize(count); rt->get_uniform_value_uint(handle, u.uints.data(), count); break;
            case reshade::api::format::r32_typeless: {
                auto values = std::make_unique<bool[]>(count); rt->get_uniform_value_bool(handle, values.get(), count);
                for (size_t i = 0; i < count; ++i) u.uints.push_back(values[i] ? 1 : 0);
                break;
            }
            default: return;
            }
            uniforms.push_back(std::move(u));
        });
        r->enumerate_techniques(nullptr, [this](runtime *rt, auto handle) {
            char effect[1024]{}, name[1024]{};
            rt->get_technique_effect_name(handle, effect); rt->get_technique_name(handle, name);
            techniques.push_back({effect, name, rt->get_technique_state(handle)});
        });
    }
    void restore(runtime *r) const {
        for (auto &u : uniforms) {
            auto handle = r->find_uniform_variable(u.effect.c_str(), u.name.c_str());
            if (!handle.handle) continue;
            reshade::api::format type{}; uint32_t rows = 0, cols = 0, arrays = 0;
            r->get_uniform_variable_type(handle, &type, &rows, &cols, &arrays);
            size_t count = size_t(rows) * cols * (arrays ? arrays : 1);
            if (type != u.type || count != u.floats.size() + u.ints.size() + u.uints.size()) continue;
            if (!u.floats.empty()) r->set_uniform_value_float(handle, u.floats.data(), count);
            else if (!u.ints.empty()) r->set_uniform_value_int(handle, u.ints.data(), count);
            else if (type == reshade::api::format::r32_uint) r->set_uniform_value_uint(handle, u.uints.data(), count);
            else {
                auto values = std::make_unique<bool[]>(count);
                for (size_t i = 0; i < count; ++i) values[i] = u.uints[i] != 0;
                r->set_uniform_value_bool(handle, values.get(), count);
            }
        }
        std::vector<reshade::api::effect_technique> order;
        for (auto &t : techniques) {
            auto handle = r->find_technique(t.effect.c_str(), t.name.c_str());
            if (!handle.handle) continue;
            r->set_technique_state(handle, t.enabled); order.push_back(handle);
        }
        if (!order.empty()) r->reorder_techniques(order.size(), order.data());
    }
};
