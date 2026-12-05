shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded;

uniform vec4 u_primary_color : source_color = vec4(1.0, 0.42, 0.16, 1.0);
uniform vec4 u_secondary_color : source_color = vec4(1.0, 0.85, 0.4, 1.0);
uniform float u_progress : hint_range(0.0, 1.0) = 0.3;
uniform int u_mode = 0; // 0 = radial ring, 1 = beam, 2 = aura

void fragment() {
	vec2 p = UV * 2.0 - vec2(1.0);
	float r = length(p);
	float fade = sin(clamp(u_progress, 0.0, 1.0) * 3.14159);
	float intensity = 0.0;

	if (u_mode == 0) {
		float wave = abs(r - mix(0.15, 0.95, u_progress));
		float ring = exp(-wave * 9.0);
		float core = (1.0 - smoothstep(0.0, 0.9, r)) * (1.0 - u_progress);
		intensity = (ring * 1.2 + core * 0.55) * fade;
	} else if (u_mode == 1) {
		float bolt = exp(-abs(p.y + sin(UV.x * 18.0 - TIME * 28.0) * 0.14) * 7.5);
		intensity = bolt * fade * (1.0 - smoothstep(0.85, 1.0, UV.x));
	} else {
		float aura = smoothstep(0.95, 0.25, r) * (0.65 + 0.35 * sin(atan(p.y, p.x) * 8.0 + TIME * 8.0));
		intensity = aura * fade;
	}

	vec3 col = mix(u_primary_color.rgb, u_secondary_color.rgb, clamp(intensity, 0.0, 1.0));
	ALBEDO = col * 1.4;
	ALPHA = clamp(intensity, 0.0, 1.0);
}
