shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform vec4 u_albedo : source_color = vec4(0.26, 0.58, 0.27, 1.0);
uniform sampler2D u_albedo_tex : source_color, filter_linear_mipmap;
uniform bool u_has_tex = false;
uniform vec2 u_wind_dir = vec2(0.82, 0.57);
uniform float u_wind_strength = 0.24;
uniform float u_wind_speed = 2.1;
uniform float u_wetness : hint_range(0.0, 1.0) = 0.0;
uniform vec3 u_hero_pos = vec3(999.0, 0.0, 999.0);

varying float v_tip_factor;
varying float v_gust_shimmer;

void vertex() {
	vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float h_weight = clamp(VERTEX.y * 1.35, 0.0, 1.0);
	h_weight = h_weight * h_weight;
	v_tip_factor = h_weight;

	vec2 wind_n = normalize(length(u_wind_dir) > 0.001 ? u_wind_dir : vec2(0.82, 0.57));
	vec2 wind_perp = vec2(-wind_n.y, wind_n.x);

	// Travelling macro wind gusts + cross-breeze eddy + high-frequency blade/leaf flutter
	float gust_phase = dot(wp.xz, wind_n) * 0.38 - TIME * u_wind_speed;
	float primary_gust = sin(gust_phase) * 0.60 + sin(gust_phase * 0.47 + 1.3) * 0.25 + 0.32;
	float cross_eddy = cos(dot(wp.xz, wind_perp) * 0.65 + TIME * (u_wind_speed * 0.78)) * 0.18;
	float micro_flutter = sin(TIME * (u_wind_speed * 2.45) + wp.x * 2.3 + wp.z * 2.7) * 0.24;

	v_gust_shimmer = clamp(primary_gust * 0.5 + 0.5, 0.0, 1.0);
	vec2 wind_disp = (wind_n * (primary_gust + micro_flutter) + wind_perp * cross_eddy) * u_wind_strength * h_weight;

	// Part grass blades & low foliage smoothly when the hero walks or dodges through them
	vec2 away = wp.xz - u_hero_pos.xz;
	float dist = length(away);
	vec2 push = dist < 1.95 && dist > 0.01
		? normalize(away) * pow(1.0 - dist / 1.95, 1.6) * 0.62 * h_weight
		: vec2(0.0);

	VERTEX.xz += wind_disp + push;
	VERTEX.y -= length(wind_disp + push) * 0.24 * h_weight;
}

void fragment() {
	vec4 tex_col = u_has_tex ? texture(u_albedo_tex, UV) : vec4(1.0);
	vec3 base_col = u_albedo.rgb * tex_col.rgb;

	// Root ambient occlusion + sunlit tip chlorophyll warmth + subtle gust sheen variation
	vec3 root_col = base_col * 0.66;
	vec3 tip_col = base_col * mix(vec3(1.10, 1.15, 0.92), vec3(1.18, 1.24, 0.98), v_gust_shimmer);
	vec3 grad_col = mix(root_col, tip_col, v_tip_factor);

	ALBEDO = mix(grad_col, grad_col * 0.74, u_wetness * 0.75);
	ROUGHNESS = mix(0.64, 0.20, u_wetness);
	SPECULAR = mix(0.38, 0.78, u_wetness);
	BACKLIGHT = vec3(0.22, 0.34, 0.12) * (0.35 + 0.65 * v_tip_factor);
}
