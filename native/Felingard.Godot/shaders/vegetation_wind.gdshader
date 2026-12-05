shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled;

uniform vec4 u_albedo : source_color = vec4(0.25, 0.62, 0.28, 1.0);
uniform float u_wind_strength = 0.22;
uniform float u_wind_speed = 1.8;
uniform vec3 u_hero_pos = vec3(999.0, 0.0, 999.0);

void vertex() {
	vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float h_weight = clamp(VERTEX.y * 0.6, 0.0, 1.0);
	float sway = sin(TIME * u_wind_speed + wp.x * 0.45 + wp.z * 0.35) * u_wind_strength * h_weight;
	float gust = cos(TIME * u_wind_speed * 0.6 + wp.z * 0.7) * u_wind_strength * 0.45 * h_weight;

	vec2 away = wp.xz - u_hero_pos.xz;
	float dist = length(away);
	vec2 push = dist < 2.2 && dist > 0.01 ? normalize(away) * (1.0 - dist / 2.2) * 0.45 * h_weight : vec2(0.0);

	VERTEX.x += sway + push.x;
	VERTEX.z += gust + push.y;
}

void fragment() {
	ALBEDO = u_albedo.rgb;
	ROUGHNESS = 0.78;
}
