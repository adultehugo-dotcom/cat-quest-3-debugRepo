shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform vec4 u_albedo : source_color = vec4(0.28, 0.64, 0.29, 1.0);
uniform sampler2D u_albedo_tex : source_color, filter_linear_mipmap;
uniform bool u_has_tex = false;
uniform vec2 u_wind_dir = vec2(0.82, 0.57);
uniform float u_wind_strength = 0.24;
uniform float u_wind_speed = 2.1;
uniform float u_wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec3 u_hero_pos = vec3(999.0, 0.0, 999.0);

varying float v_tip_factor;

void vertex() {
	vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float h_weight = clamp(VERTEX.y * 1.35, 0.0, 1.0);
	h_weight = h_weight * h_weight;
	v_tip_factor = h_weight;

	vec2 wind_n = normalize(length(u_wind_dir) > 0.001 ? u_wind_dir : vec2(0.82, 0.57));
	float phase = dot(wp.xz, wind_n) * 0.55 - TIME * u_wind_speed;
	float primary_wave = sin(phase) * 0.65 + 0.35;
	float micro_flutter = sin(TIME * (u_wind_speed * 2.3) + wp.x * 1.9 + wp.z * 2.1) * 0.28;
	vec2 wind_disp = wind_n * (primary_wave + micro_flutter) * u_wind_strength * h_weight;

	// Part grass blades interactively when the hero walks or dodges through them
	vec2 away = wp.xz - u_hero_pos.xz;
	float dist = length(away);
	vec2 push = dist < 1.85 && dist > 0.01
		? normalize(away) * pow(1.0 - dist / 1.85, 1.5) * 0.58 * h_weight
		: vec2(0.0);

	VERTEX.xz += wind_disp + push;
	VERTEX.y -= length(wind_disp + push) * 0.22 * h_weight;
}

void fragment() {
	vec4 tex_col = u_has_tex ? texture(u_albedo_tex, UV) : vec4(1.0);
	vec3 base_col = u_albedo.rgb * tex_col.rgb;
	// Subtle sunlit tip highlight and root ambient occlusion
	vec3 grad_col = mix(base_col * 0.72, base_col * vec3(1.14, 1.18, 0.96), v_tip_factor);
	ALBEDO = mix(grad_col, grad_col * 0.74, u_wetness * 0.75);
	ROUGHNESS = mix(0.68, 0.24, u_wetness);
	SPECULAR = mix(0.35, 0.75, u_wetness);
	BACKLIGHT = vec3(0.18, 0.28, 0.10) * v_tip_factor;
}
