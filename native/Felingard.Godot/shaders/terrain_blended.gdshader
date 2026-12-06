shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D tex_grass_albedo : source_color, repeat_enable, filter_linear_mipmap;
uniform sampler2D tex_grass_normal : hint_normal, repeat_enable, filter_linear_mipmap;
uniform sampler2D tex_forest_albedo : source_color, repeat_enable, filter_linear_mipmap;
uniform sampler2D tex_forest_normal : hint_normal, repeat_enable, filter_linear_mipmap;
uniform sampler2D tex_snow_albedo : source_color, repeat_enable, filter_linear_mipmap;
uniform sampler2D tex_snow_normal : hint_normal, repeat_enable, filter_linear_mipmap;
uniform sampler2D tex_path_albedo : source_color, repeat_enable, filter_linear_mipmap;
uniform sampler2D tex_path_normal : hint_normal, repeat_enable, filter_linear_mipmap;

uniform vec3 island_tint : source_color = vec3(1.0, 1.0, 1.0);
uniform float tint_strength : hint_range(0.0, 1.0) = 0.0;
uniform float tile_size = 7.5;
uniform vec3 sand_color : source_color = vec3(0.80, 0.70, 0.50);
uniform vec3 seabed_color : source_color = vec3(0.22, 0.40, 0.46);
uniform float u_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_world_pos;
varying vec4 v_weights;

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    v_weights = COLOR;
}

void fragment() {
    vec2 uv_world = v_world_pos.xz / max(tile_size, 0.5);
    vec2 uv_path = v_world_pos.xz / max(tile_size * 0.72, 0.5);

    vec4 w = v_weights;
    float sum_w = w.r + w.g + w.b + w.a;
    if (sum_w < 0.001) {
        w = vec4(1.0, 0.0, 0.0, 0.0);
    } else {
        w /= sum_w;
    }

    vec3 c_grass = texture(tex_grass_albedo, uv_world).rgb;
    vec3 c_forest = texture(tex_forest_albedo, uv_world).rgb;
    vec3 c_snow = texture(tex_snow_albedo, uv_world).rgb * 0.86;
    vec3 c_path = texture(tex_path_albedo, uv_path).rgb;

    vec3 n_grass = texture(tex_grass_normal, uv_world).rgb;
    vec3 n_forest = texture(tex_forest_normal, uv_world).rgb;
    vec3 n_snow = texture(tex_snow_normal, uv_world).rgb;
    vec3 n_path = texture(tex_path_normal, uv_path).rgb;

    vec3 albedo = c_grass * w.r + c_forest * w.g + c_snow * w.b + c_path * w.a;
    vec3 n_blend = n_grass * w.r + n_forest * w.g + n_snow * w.b + n_path * w.a;
    vec3 nrm = normalize(n_blend * 2.0 - 1.0) * 0.5 + 0.5;

    // Warm painterly island tint (tropical, mountain, mystic, desert, volcanic...)
    vec3 tinted = mix(albedo, albedo * island_tint * 1.04, tint_strength);

    // Subtle macro tonal variation so big plains feel hand-painted
    float macro_wave = sin(v_world_pos.x * 0.11) * cos(v_world_pos.z * 0.11) * 0.04;
    tinted *= (1.0 + macro_wave);

    // Shoreline beach sand & submerged seabed tint based on elevation
    float beach_mask = 1.0 - smoothstep(-0.08, 0.24, v_world_pos.y);
    float sub_mask = 1.0 - smoothstep(-0.65, -0.10, v_world_pos.y);
    vec3 sand_tex = mix(sand_color, c_path * sand_color * 1.15, 0.35);
    vec3 final_col = mix(tinted, sand_tex, beach_mask * (1.0 - w.b * 0.55));
    final_col = mix(final_col, seabed_color, sub_mask * 0.72);

    // Progressive rain ground wetness & puddle accumulation (darkens porous soil/stone, lowers roughness, boosts reflections)
    float wet_factor = clamp(u_wetness + beach_mask * 0.45, 0.0, 1.0);
    float puddle_noise = sin(v_world_pos.x * 0.52 + cos(v_world_pos.z * 0.37)) * cos(v_world_pos.z * 0.48 - sin(v_world_pos.x * 0.41));
    float puddle_mask = smoothstep(0.18, 0.68, puddle_noise * 0.5 + 0.5) * u_wetness * (1.0 - w.b * 0.75);

    final_col *= mix(1.0, 0.66, wet_factor * 0.85);
    final_col = mix(final_col, final_col * vec3(0.78, 0.86, 0.96), puddle_mask * 0.55);

    ALBEDO = clamp(final_col * 0.94, vec3(0.0), vec3(0.96));
    NORMAL_MAP = nrm;
    NORMAL_MAP_DEPTH = mix(0.88, 0.18, puddle_mask);
    float base_rough = mix(0.84, 0.58, w.b * 0.45 + beach_mask * 0.35 + w.a * 0.22);
    ROUGHNESS = mix(base_rough, 0.14, clamp(wet_factor * 0.62 + puddle_mask * 0.65, 0.0, 0.92));
    SPECULAR = mix(0.48, 0.88, wet_factor);
    METALLIC = mix(0.02, 0.08, puddle_mask);
}
