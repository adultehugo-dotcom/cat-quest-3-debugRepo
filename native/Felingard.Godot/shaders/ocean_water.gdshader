shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform vec3 u_shallow_color : source_color = vec3(0.14, 0.72, 0.78);
uniform vec3 u_mid_color : source_color = vec3(0.07, 0.42, 0.66);
uniform vec3 u_deep_color : source_color = vec3(0.03, 0.18, 0.38);
uniform vec3 u_foam_color : source_color = vec3(0.95, 0.99, 1.0);
uniform vec3 u_sky_color : source_color = vec3(0.62, 0.85, 1.0);
uniform float u_wave_scale = 0.85;

// Explicit island uniforms (xy = center XZ, z = baseRadius, w = isFelingard)
uniform vec4 u_island_0 = vec4(0.0, 0.0, 52.5, 1.0);
uniform vec4 u_island_1 = vec4(96.0, 86.0, 22.0, 0.0);
uniform vec4 u_island_2 = vec4(-96.0, -86.0, 23.0, 0.0);
uniform vec4 u_island_3 = vec4(96.0, -86.0, 21.0, 0.0);
uniform vec4 u_island_4 = vec4(-96.0, 86.0, 22.0, 0.0);
uniform vec4 u_island_5 = vec4(115.0, 0.0, 20.0, 0.0);
uniform vec4 u_island_6 = vec4(0.0, 115.0, 21.0, 0.0);
uniform vec4 u_island_7 = vec4(0.0, -115.0, 22.0, 0.0);

uniform vec2 u_ship_pos = vec2(999.0, 999.0);
uniform vec2 u_ship_forward = vec2(0.0, -1.0);
uniform float u_ship_speed = 0.0;

varying vec3 v_world_pos;
varying float v_coast_dist;
varying float v_crest;

float island_coast_radius(float angle, float base_r, float is_main) {
	if (is_main > 0.5) {
		return 52.5 + 2.2 * cos(angle * 2.0 - 0.5) + 1.5 * sin(angle * 3.0 + 0.9) + 1.0 * cos(angle * 5.0 - 0.3);
	}
	return base_r + 2.0 * cos(angle * 2.0 - 0.3) + 1.5 * sin(angle * 3.0 + 0.7) + 0.8 * cos(angle * 5.0 - 0.1);
}

float eval_one_island(vec2 p, vec4 isl) {
	if (isl.z <= 0.1) return 999.0;
	vec2 d = p - isl.xy;
	float dist = length(d);
	float ang = atan(d.y, d.x);
	float r = island_coast_radius(ang, isl.z, isl.w) + 0.6;
	return dist - r;
}

float sample_coast_sdf(vec2 p) {
	float min_d = eval_one_island(p, u_island_0);
	min_d = min(min_d, eval_one_island(p, u_island_1));
	min_d = min(min_d, eval_one_island(p, u_island_2));
	min_d = min(min_d, eval_one_island(p, u_island_3));
	min_d = min(min_d, eval_one_island(p, u_island_4));
	min_d = min(min_d, eval_one_island(p, u_island_5));
	min_d = min(min_d, eval_one_island(p, u_island_6));
	min_d = min(min_d, eval_one_island(p, u_island_7));
	return min_d;
}

vec3 gerstner_wave(vec2 p, vec2 dir, float steepness, float wavelength, float speed, float t, inout vec3 tangent, inout vec3 binormal) {
	float k = 6.2831853 / wavelength;
	float c = sqrt(9.8 / k) * speed;
	vec2 d = normalize(dir);
	float f = k * (dot(d, p) - c * t);
	float a = steepness / k;

	tangent += vec3(
		-d.x * d.x * (steepness * sin(f)),
		d.x * (steepness * cos(f)),
		-d.x * d.y * (steepness * sin(f))
	);
	binormal += vec3(
		-d.x * d.y * (steepness * sin(f)),
		d.y * (steepness * cos(f)),
		-d.y * d.y * (steepness * sin(f))
	);
	return vec3(d.x * (a * cos(f)), a * sin(f), d.y * (a * cos(f)));
}

void vertex() {
	vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float coast_d = sample_coast_sdf(wp.xz);
	float damp = smoothstep(0.0, 10.0, coast_d) * u_wave_scale;

	vec3 tangent = vec3(1.0, 0.0, 0.0);
	vec3 binormal = vec3(0.0, 0.0, 1.0);
	vec3 disp = vec3(0.0);
	float t = TIME;

	disp += gerstner_wave(wp.xz, vec2(0.85, 0.52), 0.08 * damp, 18.0, 0.72, t, tangent, binormal);
	disp += gerstner_wave(wp.xz, vec2(-0.62, 0.78), 0.065 * damp, 12.5, 0.85, t, tangent, binormal);
	disp += gerstner_wave(wp.xz, vec2(0.25, -0.96), 0.05 * damp, 8.2, 0.95, t, tangent, binormal);
	disp += gerstner_wave(wp.xz, vec2(-0.92, -0.38), 0.035 * damp, 5.4, 1.10, t, tangent, binormal);

	// Depress water cleanly beneath dry island interiors so waves never poke through land
	float land_sink = smoothstep(-0.2, -2.6, coast_d) * 1.4;
	disp.y -= land_sink;

	VERTEX += disp;
	NORMAL = normalize(cross(binormal, tangent));
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	v_coast_dist = coast_d;
	v_crest = clamp(disp.y * 2.2 + 0.5, 0.0, 1.0);
}

float hash21(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float noise2d(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = hash21(i);
	float b = hash21(i + vec2(1.0, 0.0));
	float c = hash21(i + vec2(0.0, 1.0));
	float d = hash21(i + vec2(1.0, 1.0));
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void fragment() {
	if (v_coast_dist < -1.4) discard;

	float t = TIME;
	float depth_t = clamp(v_coast_dist / 22.0, 0.0, 1.0);
	vec3 water_col = mix(u_shallow_color, u_mid_color, smoothstep(0.0, 0.45, depth_t));
	water_col = mix(water_col, u_deep_color, smoothstep(0.35, 1.0, depth_t));

	vec2 cuv = v_world_pos.xz * 0.34;
	float c1 = noise2d(cuv + vec2(t * 0.32, t * 0.21));
	float c2 = noise2d(cuv * 1.45 - vec2(t * 0.27, -t * 0.18));
	float caustics = smoothstep(0.55, 0.92, c1 * c2 * 2.1) * (1.0 - smoothstep(1.0, 14.0, v_coast_dist));
	water_col += vec3(0.24, 0.46, 0.48) * caustics;

	float n_foam = noise2d(v_world_pos.xz * 0.65 + vec2(t * 0.35, -t * 0.25));
	float edge_foam = (1.0 - smoothstep(-0.2, 1.9 + n_foam * 0.8, v_coast_dist)) * step(-1.2, v_coast_dist);
	float surf_wave = sin(v_coast_dist * 3.1 - t * 2.8 + n_foam * 2.4) * 0.5 + 0.5;
	float surf_band = smoothstep(0.72, 0.96, surf_wave) * (1.0 - smoothstep(1.2, 5.2, v_coast_dist)) * step(-0.2, v_coast_dist);

	float wake = 0.0;
	if (u_ship_speed > 0.05) {
		vec2 rel = v_world_pos.xz - u_ship_pos;
		vec2 fwd = normalize(u_ship_forward);
		vec2 right = vec2(-fwd.y, fwd.x);
		float aft = -dot(rel, fwd);
		float lat = abs(dot(rel, right));
		if (aft > -2.6 && aft < 16.0) {
			float half_w = 1.15 + max(0.0, aft) * 0.24;
			float v_arm = exp(-pow((lat - half_w) * 1.5, 2.0)) * smoothstep(16.0, 0.0, aft) * smoothstep(-2.6, 0.2, aft);
			float bow = exp(-dot(rel - fwd * 2.2, rel - fwd * 2.2) * 0.55);
			wake = clamp((v_arm * 0.85 + bow * 0.9) * clamp(u_ship_speed, 0.0, 1.0) * (0.65 + 0.35 * n_foam), 0.0, 1.0);
		}
	}

	float total_foam = clamp(edge_foam + surf_band * 0.65 + wake + smoothstep(0.84, 0.99, v_crest) * 0.20, 0.0, 1.0);
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.6);
	vec3 col = mix(water_col, u_sky_color, fresnel * 0.42);
	col = mix(col, u_foam_color, total_foam);

	ALBEDO = col;
	ROUGHNESS = mix(0.14, 0.72, total_foam);
	SPECULAR = 0.65;
	ALPHA = mix(0.92, 1.0, total_foam);
}
