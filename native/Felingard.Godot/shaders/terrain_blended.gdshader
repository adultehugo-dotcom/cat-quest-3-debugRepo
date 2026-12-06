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
uniform vec3 sand_color : source_color = vec3(0.81, 0.71, 0.52);
uniform vec3 rock_cliff_color : source_color = vec3(0.42, 0.39, 0.36);
uniform vec3 seabed_color : source_color = vec3(0.18, 0.36, 0.42);
uniform float u_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_world_pos;
varying vec3 v_world_nrm;
varying vec4 v_weights;

float hash21(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(
		mix(hash21(i), hash21(i + vec2(1.0, 0.0)), u.x),
		mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), u.x),
		u.y
	);
}

void vertex() {
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_world_nrm = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	v_weights = COLOR;
}

void fragment() {
	vec2 uv_primary = v_world_pos.xz / max(tile_size, 0.5);
	// Rotated secondary macro UV scale to break up repetitive tiling across wide plains
	mat2 rot_macro = mat2(vec2(0.866, -0.500), vec2(0.500, 0.866));
	vec2 uv_secondary = (rot_macro * v_world_pos.xz) / max(tile_size * 2.35, 0.5);
	vec2 uv_path = v_world_pos.xz / max(tile_size * 0.72, 0.5);

	float blend_noise = smoothstep(0.28, 0.72, value_noise(v_world_pos.xz * 0.14));

	vec4 w = v_weights;
	float sum_w = w.r + w.g + w.b + w.a;
	if (sum_w < 0.001) {
		w = vec4(1.0, 0.0, 0.0, 0.0);
	} else {
		w /= sum_w;
	}

	vec3 c_grass = mix(texture(tex_grass_albedo, uv_primary).rgb, texture(tex_grass_albedo, uv_secondary).rgb, blend_noise * 0.48);
	vec3 c_forest = mix(texture(tex_forest_albedo, uv_primary).rgb, texture(tex_forest_albedo, uv_secondary).rgb, blend_noise * 0.48);
	vec3 c_snow = mix(texture(tex_snow_albedo, uv_primary).rgb, texture(tex_snow_albedo, uv_secondary).rgb, blend_noise * 0.42) * 0.88;
	vec3 c_path = texture(tex_path_albedo, uv_path).rgb;

	vec3 n_grass = mix(texture(tex_grass_normal, uv_primary).rgb, texture(tex_grass_normal, uv_secondary).rgb, blend_noise * 0.45);
	vec3 n_forest = mix(texture(tex_forest_normal, uv_primary).rgb, texture(tex_forest_normal, uv_secondary).rgb, blend_noise * 0.45);
	vec3 n_snow = texture(tex_snow_normal, uv_primary).rgb;
	vec3 n_path = texture(tex_path_normal, uv_path).rgb;

	vec3 albedo = c_grass * w.r + c_forest * w.g + c_snow * w.b + c_path * w.a;
	vec3 n_blend = n_grass * w.r + n_forest * w.g + n_snow * w.b + n_path * w.a;

	// Natural rocky outcrop blending on steeper terrain slopes
	float slope = 1.0 - clamp(v_world_nrm.y, 0.0, 1.0);
	float cliff_mask = smoothstep(0.10, 0.34, slope) * (1.0 - w.a * 0.8);
	vec3 rock_detail = mix(rock_cliff_color, c_path * rock_cliff_color * 1.45, 0.55);
	albedo = mix(albedo, rock_detail, cliff_mask * 0.78);
	n_blend = mix(n_blend, n_path, cliff_mask * 0.75);

	vec3 nrm = normalize(n_blend * 2.0 - 1.0) * 0.5 + 0.5;

	// Natural biome tint & organic macro soil/foliage variation
	vec3 tinted = mix(albedo, albedo * island_tint * 1.03, tint_strength);
	float macro_var = (value_noise(v_world_pos.xz * 0.08) - 0.5) * 0.11;
	tinted *= (1.0 + macro_var);

	// Shoreline beach sand, tidal wet-wash band & submerged seabed gradient
	float beach_mask = 1.0 - smoothstep(-0.08, 0.28, v_world_pos.y);
	float tidal_wet_band = 1.0 - smoothstep(-0.06, 0.11, v_world_pos.y);
	float sub_mask = 1.0 - smoothstep(-0.85, -0.05, v_world_pos.y);

	float sand_grain = (value_noise(v_world_pos.xz * 3.8) - 0.5) * 0.08;
	vec3 sand_tex = mix(sand_color + vec3(sand_grain), c_path * sand_color * 1.12, 0.28);
	vec3 final_col = mix(tinted, sand_tex, beach_mask * (1.0 - w.b * 0.55));
	final_col = mix(final_col, seabed_color, sub_mask * 0.65);

	// Underwater sunlight caustics on submerged coastal slopes & sandy shallows
	if (v_world_pos.y < 0.02) {
		float sub_depth = clamp(-v_world_pos.y, 0.0, 3.0);
		float c1 = sin(v_world_pos.x * 0.86 + TIME * 1.65 + sin(v_world_pos.z * 0.58 - TIME * 1.10) * 1.7);
		float c2 = cos(v_world_pos.z * 0.96 - TIME * 1.45 + cos(v_world_pos.x * 0.64 + TIME * 0.98) * 1.6);
		float caustic = pow(clamp((c1 * c2) * 0.48 + 0.52, 0.0, 1.0), 3.2);
		float caustic_fade = smoothstep(0.02, -0.08, v_world_pos.y) * exp(-sub_depth * 0.45);
		final_col += vec3(0.22, 0.52, 0.50) * caustic * caustic_fade * 0.55;
	}

	// Progressive rain ground wetness, tidal wave-wash sheen & puddle accumulation
	float wet_factor = clamp(u_wetness + tidal_wet_band * 0.72 + beach_mask * 0.25, 0.0, 1.0);
	float puddle_noise = value_noise(v_world_pos.xz * 0.36);
	float puddle_mask = smoothstep(0.54, 0.78, puddle_noise) * u_wetness * (1.0 - w.b * 0.75) * (1.0 - cliff_mask);

	final_col *= mix(1.0, 0.68, wet_factor * 0.80);
	final_col = mix(final_col, final_col * vec3(0.80, 0.88, 0.96), puddle_mask * 0.50);

	ALBEDO = clamp(final_col * 0.95, vec3(0.0), vec3(0.96));
	NORMAL_MAP = nrm;
	NORMAL_MAP_DEPTH = mix(0.92, 0.16, clamp(puddle_mask + tidal_wet_band * 0.45, 0.0, 1.0));
	float base_rough = mix(0.84, 0.58, w.b * 0.42 + beach_mask * 0.30 + w.a * 0.22);
	ROUGHNESS = mix(base_rough, 0.12, clamp(wet_factor * 0.65 + puddle_mask * 0.68, 0.0, 0.94));
	SPECULAR = mix(0.45, 0.88, wet_factor);
	METALLIC = mix(0.02, 0.06, puddle_mask);
}
