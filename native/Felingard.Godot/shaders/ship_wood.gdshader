shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 u_base_wood_color : source_color = vec3(0.32, 0.20, 0.12);
uniform vec3 u_grain_dark_color : source_color = vec3(0.18, 0.11, 0.06);
uniform vec3 u_weather_tint : source_color = vec3(0.36, 0.33, 0.29);
uniform float u_grain_scale = 5.5;
uniform float u_plank_width = 0.26;
uniform float u_base_roughness : hint_range(0.1, 1.0) = 0.62;
uniform float u_weathering : hint_range(0.0, 1.0) = 0.35;
uniform float u_wetness : hint_range(0.0, 1.0) = 0.0;

varying vec3 v_local_pos;
varying vec3 v_world_pos;
varying vec3 v_local_nrm;

float hash21(vec2 p) {
	p = fract(p * vec2(127.1, 311.7));
	p += dot(p, p + 34.5);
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
	v_local_nrm = NORMAL;
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// Tri-planar / object-aligned wood coordinates so cylindrical masts, yardarms & hull planks all have elongated grain
	vec3 an = abs(normalize(v_local_nrm));
	vec2 uv_wood = (an.y > 0.6)
		? v_local_pos.xz
		: ((an.x > an.z) ? v_local_pos.zy : v_local_pos.xy);

	float plank_id = floor(uv_wood.x / max(0.05, u_plank_width));
	float plank_rand = hash21(vec2(plank_id, 17.3));
	float plank_edge = abs(fract(uv_wood.x / max(0.05, u_plank_width)) - 0.5) * 2.0;
	float seam_groove = smoothstep(0.90, 0.99, plank_edge);

	// Anisotropic elongated wood fibers + subtle knot curl
	vec2 fiber_uv = vec2(uv_wood.x * u_grain_scale * 3.8 + plank_rand * 11.0, uv_wood.y * u_grain_scale * 0.55);
	float knot = noise2(uv_wood * 2.4 + vec2(plank_rand * 5.0));
	float ring_pattern = sin((fiber_uv.x + knot * 2.6) * 3.14159);
	float fine_fiber = noise2(fiber_uv * vec2(4.5, 1.2));
	float grain = clamp(ring_pattern * 0.35 + fine_fiber * 0.45 + 0.35, 0.0, 1.0);

	// Per-plank natural tonal variation
	vec3 wood_col = mix(u_grain_dark_color, u_base_wood_color, grain);
	wood_col *= (0.90 + plank_rand * 0.20);

	// Subtle salt-spray & sun weathering + seam darkening
	float weather_noise = noise2(uv_wood * 1.8 + vec2(3.7, 9.1));
	float salt_mask = clamp((1.0 - smoothstep(-0.2, 1.6, v_local_pos.y)) * 0.45 + weather_noise * u_weathering, 0.0, 1.0);
	wood_col = mix(wood_col, u_weather_tint, salt_mask * 0.38);
	wood_col *= (1.0 - seam_groove * 0.45);

	// Micro-normal perturbation from wood fibers & plank seams
	float d_fiber = (fine_fiber - 0.5) * 0.14;
	float d_seam = (plank_edge > 0.88 ? (uv_wood.x > 0.0 ? 0.22 : -0.22) : 0.0);
	NORMAL = normalize(NORMAL + vec3(d_fiber + d_seam, 0.0, d_fiber * 0.5));

	// Rain & sea-spray wetness response
	float local_wet = clamp(u_wetness + (1.0 - smoothstep(-0.35, 0.65, v_local_pos.y)) * 0.35, 0.0, 1.0);
	wood_col *= mix(1.0, 0.68, local_wet * 0.75);

	float rough = clamp(u_base_roughness + (1.0 - grain) * 0.14 + salt_mask * 0.12 - plank_rand * 0.06, 0.24, 0.92);
	ALBEDO = wood_col;
	ROUGHNESS = mix(rough, 0.22, local_wet * 0.70);
	SPECULAR = mix(0.42, 0.78, local_wet);
	METALLIC = 0.02;
}
