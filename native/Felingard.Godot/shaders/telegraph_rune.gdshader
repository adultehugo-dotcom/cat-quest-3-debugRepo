shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

// 0 = circle, 1 = cone, 2 = line, 3 = ring
uniform int u_shape = 0;
uniform float u_progress : hint_range(0.0, 1.0) = 0.5;
uniform float u_inner_ratio : hint_range(0.0, 0.95) = 0.45;
uniform float u_half_arc : hint_range(0.05, 3.14159) = 0.78;
uniform vec4 u_color : source_color = vec4(1.0, 0.23, 0.19, 0.85);

void fragment() {
	vec2 p = UV * 2.0 - vec2(1.0);
	float r = length(p);
	float mask = 0.0;
	float border = 0.0;
	float fill = 0.0;

	if (u_shape == 0) {
		mask = 1.0 - smoothstep(0.96, 1.0, r);
		border = smoothstep(0.86, 0.93, r) * mask;
		fill = (1.0 - smoothstep(u_progress - 0.04, u_progress + 0.01, r)) * mask;
	} else if (u_shape == 1) {
		float ang = abs(atan(p.y, p.x));
		float in_arc = 1.0 - smoothstep(u_half_arc - 0.04, u_half_arc + 0.02, ang);
		mask = (1.0 - smoothstep(0.96, 1.0, r)) * in_arc;
		border = max(smoothstep(0.87, 0.94, r), smoothstep(u_half_arc - 0.07, u_half_arc - 0.01, ang)) * mask;
		fill = (1.0 - smoothstep(u_progress - 0.04, u_progress + 0.01, r)) * mask;
	} else if (u_shape == 2) {
		float bx = max(abs(p.x), abs(p.y));
		mask = 1.0 - smoothstep(0.96, 1.0, bx);
		border = smoothstep(0.86, 0.95, bx) * mask;
		fill = (1.0 - smoothstep(u_progress - 0.03, u_progress + 0.01, UV.x)) * mask;
	} else {
		float outer = 1.0 - smoothstep(0.96, 1.0, r);
		float inner = smoothstep(u_inner_ratio - 0.02, u_inner_ratio + 0.02, r);
		mask = outer * inner;
		border = max(smoothstep(0.89, 0.95, r), 1.0 - smoothstep(u_inner_ratio, u_inner_ratio + 0.06, r)) * mask;
		float band_pos = (r - u_inner_ratio) / max(0.05, 1.0 - u_inner_ratio);
		fill = (1.0 - smoothstep(u_progress - 0.05, u_progress + 0.01, band_pos)) * mask;
	}

	float pulse = 0.85 + 0.15 * sin(TIME * 12.0);
	float rune = 0.5 + 0.5 * sin(atan(p.y, p.x) * 16.0 + TIME * 4.0);
	vec3 col = mix(u_color.rgb, vec3(1.0, 0.95, 0.8), border * (0.55 + 0.3 * rune));
	float alpha = mask * (0.18 + fill * 0.42 + border * 0.65) * pulse * u_color.a;

	if (alpha < 0.01) discard;
	ALBEDO = col;
	ALPHA = clamp(alpha, 0.0, 0.95);
}
