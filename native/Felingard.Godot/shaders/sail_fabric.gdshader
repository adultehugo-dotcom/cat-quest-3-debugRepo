shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled, diffuse_burley, specular_schlick_ggx;

uniform vec3 u_albedo_color : source_color = vec3(0.95, 0.91, 0.82);
uniform vec3 u_seam_color : source_color = vec3(0.78, 0.72, 0.61);
uniform vec3 u_backlight_tint : source_color = vec3(0.42, 0.36, 0.25);
uniform float u_weave_scale = 48.0;
uniform float u_panel_count = 6.0;
uniform float u_roughness : hint_range(0.2, 1.0) = 0.82;
uniform float u_weathering : hint_range(0.0, 1.0) = 0.28;
uniform float u_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_local_pos;

float hash21(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float noise2(vec2 p) {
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
	v_local_pos = VERTEX;
}

void fragment() {
	vec2 uv = UV;
	// If mesh uses generated local coordinates without explicit UVs, fall back smoothly to local XY
	if (length(uv) < 0.0001) {
		uv = v_local_pos.xy * 0.35 + vec2(0.5);
	}

	// Fine warp & weft linen/canvas weave micro-pattern
	vec2 weave_uv = uv * u_weave_scale;
	float warp = sin(weave_uv.x * 6.28318) * 0.5 + 0.5;
	float weft = sin(weave_uv.y * 6.28318) * 0.5 + 0.5;
	float weave = mix(warp, weft, 0.5);

	// Vertical stitched sail cloth panels & reinforced hem border
	float panel_phase = abs(fract(uv.x * u_panel_count) - 0.5) * 2.0;
	float panel_seam = smoothstep(0.92, 0.99, panel_phase);

	// Subtle organic fabric weathering & salt patination
	float pat_noise = noise2(uv * 5.5 + v_local_pos.xy * 1.4);
	vec3 col = u_albedo_color * (0.94 + weave * 0.08 - (pat_noise - 0.5) * u_weathering * 0.18);
	col = mix(col, u_seam_color, panel_seam * 0.48);

	// Wet fabric darkens slightly and becomes slightly more translucent
	col *= mix(1.0, 0.78, u_wetness * 0.65);

	// Micro-normal weave response
	float nx = cos(weave_uv.x * 6.28318) * 0.07;
	float ny = cos(weave_uv.y * 6.28318) * 0.07;
	NORMAL = normalize((FRONT_FACING ? NORMAL : -NORMAL) + vec3(nx, ny, 0.0));

	ALBEDO = col;
	ROUGHNESS = clamp(mix(u_roughness + (1.0 - weave) * 0.06, 0.48, u_wetness * 0.6), 0.35, 0.95);
	SPECULAR = 0.28;
	METALLIC = 0.0;
	// Warm sunlight translucency when backlit!
	BACKLIGHT = u_backlight_tint * (1.0 - panel_seam * 0.45) * (1.0 + u_wetness * 0.25);
}
