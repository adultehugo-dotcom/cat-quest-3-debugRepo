shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D SCREEN_TEXTURE : hint_screen_texture, filter_linear_mipmap;
uniform sampler2D DEPTH_TEXTURE : hint_depth_texture, filter_linear_mipmap;

uniform float u_time = 0.0;
uniform float u_wave_amp = 1.0;
uniform vec3 u_shallow_color : source_color = vec3(0.16, 0.80, 0.76);
uniform vec3 u_mid_color : source_color = vec3(0.05, 0.45, 0.62);
uniform vec3 u_deep_color : source_color = vec3(0.015, 0.13, 0.26);
uniform vec3 u_abyss_color : source_color = vec3(0.008, 0.06, 0.15);
uniform vec3 u_foam_color : source_color = vec3(0.94, 0.97, 0.99);
uniform vec3 u_sky_reflect_color : source_color = vec3(0.64, 0.84, 0.96);
uniform vec3 u_sun_color : source_color = vec3(1.0, 0.95, 0.84);
uniform vec3 u_sun_dir = vec3(0.35, 0.85, -0.35);

// Real-time ship hull interaction state:
// xy = (ship.X, ship.Z), z = ship.Angle, w = ship.WakeIntensity (0..1)
uniform vec4 u_ship_state = vec4(0.0, 0.0, 0.0, 0.0);
uniform vec2 u_ship_vel = vec2(0.0, 0.0);

// Trajectory-driven persistent wake ring buffer recorded in world space:
// Each node: xy = worldPosXZ, z = headingRad, w = remainingStrength (0..1, speed-weighted)
uniform int u_wake_node_count = 0;
uniform vec4 u_wake_nodes[24];

varying vec3 v_world_pos;
varying vec4 v_coast_data;
varying float v_wave_h;
varying float v_hull_wake_foam;
varying float v_hull_wake_bubbles;

// Hash & 2D value noise for organic cellular foam breakup and non-repeating ripples
float hash21(vec2 p) {
	p = fract(p * vec2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return fract(p.x * p.y);
}

float value_noise(vec2 p) {
	vec2 i = floor(p);
	vec2 f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	float a = hash21(i);
	float b = hash21(i + vec2(1.0, 0.0));
	float c = hash21(i + vec2(0.0, 1.0));
	float d = hash21(i + vec2(1.0, 1.0));
	return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
}

float fbm3(vec2 p) {
	float v = 0.0;
	float a = 0.5;
	mat2 rot = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
	for (int i = 0; i < 3; i++) {
		v += a * value_noise(p);
		p = rot * p * 2.07 + vec2(13.1, 7.7);
		a *= 0.5;
	}
	return v;
}

// Synchronized 1:1 with ShipPhysics.SampleOceanWave (6-Wave Directional Trochoidal Gerstner Swell)
float gerstner_wave_height(vec2 p, float t, float amp) {
	// Wave 1: Primary trade-wind swell (dir = (0.78, 0.62), k = 0.14)
	float phi1 = (p.x * 0.1092 + p.y * 0.0868) + t * 1.25;
	float w1 = (sin(phi1) - 0.18 * cos(2.0 * phi1)) * 0.92;

	// Wave 2: Cross-swell (dir = (0.76, -0.65), k = 0.24)
	float phi2 = (p.x * 0.1824 - p.y * 0.1560) + t * 1.68;
	float w2 = (sin(phi2) - 0.15 * cos(2.0 * phi2)) * 0.58;

	// Wave 3: Long deep-ocean roller (dir = (-0.42, 0.91), k = 0.095)
	float phi3 = (-p.x * 0.0399 + p.y * 0.0865) - t * 0.82;
	float w3 = cos(phi3) * 0.50;

	// Wave 4: Mid-frequency chop (dir = (0.64, 0.77), k = 0.42)
	float phi4 = (p.x * 0.2688 + p.y * 0.3234) + t * 2.35;
	float w4 = sin(phi4) * 0.24;

	// Wave 5: Oblique wind chop (dir = (-0.83, -0.55), k = 0.64)
	float phi5 = (-p.x * 0.5312 - p.y * 0.3520) + t * 3.10;
	float w5 = sin(phi5) * 0.13;

	// Wave 6: Fine surface swell harmonic (dir = (0.31, -0.95), k = 0.88)
	float phi6 = (p.x * 0.2728 - p.y * 0.8360) - t * 3.65;
	float w6 = cos(phi6) * 0.08;

	// Multiscale secondary capillary & chop harmonics for natural non-repetitive geometry
	float phi7 = (p.x * 0.71 + p.y * 0.53) + t * 4.15;
	float phi8 = (-p.x * 0.63 + p.y * 0.79) - t * 4.60;
	float w_micro = (sin(phi7) * 0.045 + cos(phi8) * 0.035);

	return (w1 + w2 + w3 + w4 + w5 + w6 + w_micro) * 0.145 * amp;
}

// Horizontal Gerstner trochoidal displacement (pinches wave crests naturally)
vec2 gerstner_horizontal_offset(vec2 p, float t, float amp, float calm) {
	float phi1 = (p.x * 0.1092 + p.y * 0.0868) + t * 1.25;
	float phi2 = (p.x * 0.1824 - p.y * 0.1560) + t * 1.68;
	float phi3 = (-p.x * 0.0399 + p.y * 0.0865) - t * 0.82;
	vec2 disp = vec2(0.0);
	disp += vec2(0.78, 0.62) * (-cos(phi1) * 0.085);
	disp += vec2(0.76, -0.65) * (-cos(phi2) * 0.052);
	disp += vec2(-0.42, 0.91) * (sin(phi3) * 0.045);
	return disp * amp * calm;
}

// Evaluates physical hull displacement, Kelvin bow waves, and trajectory-driven persistent wake
// Returns vec3(verticalDisplacement, foamFactor, bubbleFactor)
vec3 eval_ship_hull_and_trajectory_wake(vec2 world_xz, float t) {
	float wake_int = clamp(u_ship_state.w, 0.0, 1.0);
	vec2 d = world_xz - u_ship_state.xy;
	float dist2 = dot(d, d);

	float total_disp = 0.0;
	float total_foam = 0.0;
	float total_bubbles = 0.0;

	// 1. Live hull displacement & Kelvin bow waves around the ship's current position
	if (dist2 < 900.0) {
		float c = cos(u_ship_state.z);
		float s = sin(u_ship_state.z);
		// Transform world delta into ship-local coordinates:
		// local_x = starboard (+X), local_z = aft (+Z, bow at -3.7, stern at +3.6)
		float local_x = d.x * c - d.y * s;
		float local_z = d.x * s + d.y * c;

		// Hydrostatic hull footprint depression (prevents water clipping inside lower hull)
		float hull_env = exp(-(local_x * local_x) / 3.6 - (local_z * local_z) / 14.2);
		float hull_depression = -0.19 * hull_env;
		total_disp += hull_depression;

		// Subtle concentric hull waterline lapping ripples (present even when stationary/anchored)
		float hull_ring_dist = sqrt((local_x * local_x) / 3.8 + (local_z * local_z) / 14.8);
		if (hull_ring_dist > 0.85 && hull_ring_dist < 2.4) {
			float lap_env = exp(-pow(hull_ring_dist - 1.15, 2.0) * 2.8);
			float lap_wave = sin(hull_ring_dist * 10.5 - t * 3.8) * 0.022 * lap_env;
			total_disp += lap_wave;
			total_foam += max(0.0, lap_wave * 9.0) * 0.16 * (1.0 - wake_int * 0.6);
		}

		// Speed-dependent Kelvin V-bow wave & lateral hull displacement waves
		if (wake_int > 0.025) {
			float z_from_bow = local_z + 3.75;
			if (z_from_bow > -1.3 && z_from_bow < 16.0) {
				// 19.47 deg Kelvin wedge angle + speed widening
				float spread = 0.58 + max(0.0, z_from_bow) * (0.36 + wake_int * 0.10);
				float arm_dist = abs(abs(local_x) - spread);
				float decay_z = exp(-max(0.0, z_from_bow) * 0.13);
				float kelvin_crest = exp(-(arm_dist * arm_dist) / (0.42 + max(0.0, z_from_bow) * 0.07)) * decay_z;
				float kelvin_trough = -0.55 * exp(-pow(arm_dist - 0.85, 2.0) / 0.55) * decay_z;
				float transverse_wave = cos(z_from_bow * 2.1 - t * 6.8) * exp(-(local_x * local_x) / (spread * spread + 0.8)) * decay_z * 0.35;

				total_disp += ((kelvin_crest + kelvin_trough) * 0.26 + transverse_wave * 0.11) * wake_int;
				total_foam += kelvin_crest * 0.92 * wake_int;
			}
		}
	}

	// 2. Trajectory-driven persistent wake along the boat's actual historical path!
	// Stationary boat has u_wake_node_count == 0 or node strength == 0 -> no artificial trail.
	int count = clamp(u_wake_node_count, 0, 24);
	for (int i = 0; i < count; i++) {
		vec4 node = u_wake_nodes[i];
		float node_strength = node.w;
		if (node_strength <= 0.01) {
			continue;
		}
		vec2 nd = world_xz - node.xy;
		float nd2 = dot(nd, nd);
		float age_factor = float(i) / max(1.0, float(count));
		float max_r = 3.2 + age_factor * 7.5;
		if (nd2 > max_r * max_r) {
			continue;
		}

		float nc = cos(node.z);
		float ns = sin(node.z);
		float nx = nd.x * nc - nd.y * ns; // Lateral offset from recorded trajectory tangent
		float nz = nd.x * ns + nd.y * nc; // Longitudinal offset along segment

		float lon_env = exp(-(nz * nz) / (3.8 + age_factor * 4.5));
		if (lon_env < 0.02) {
			continue;
		}

		// Diverging Kelvin lateral wave arms expanding outward with age along the curved trajectory
		float wake_half_w = 1.25 + age_factor * 4.6;
		float arm_d = abs(abs(nx) - wake_half_w);
		float arm_wave = exp(-(arm_d * arm_d) / (0.55 + age_factor * 1.35)) * lon_env;
		float arm_osc = cos(arm_d * 2.4 - t * 5.2 + float(i) * 0.7) * arm_wave;

		// Turbulent central rudder/hull slipstream along the trajectory centerline
		float center_w = 1.15 + age_factor * 2.4;
		float center_env = exp(-(nx * nx) / (center_w * center_w)) * lon_env;

		total_disp += (arm_wave * 0.11 + arm_osc * 0.05 - center_env * 0.04) * node_strength;
		total_foam = max(total_foam, (arm_wave * 0.78 + center_env * 0.64) * node_strength);
		total_bubbles = max(total_bubbles, center_env * (1.0 - age_factor * 0.35) * node_strength);
	}

	return vec3(total_disp, clamp(total_foam, 0.0, 1.0), clamp(total_bubbles, 0.0, 1.0));
}

float total_surface_height(vec2 p, float t, float amp, float calm, out float out_wake_foam, out float out_wake_bubbles) {
	float base_h = gerstner_wave_height(p, t, amp) * calm;
	vec3 ship_fx = eval_ship_hull_and_trajectory_wake(p, t);
	out_wake_foam = ship_fx.y;
	out_wake_bubbles = ship_fx.z;
	return base_h + ship_fx.x * calm;
}

void vertex() {
	vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	// R = shallow factor (1 near coast, 0 far), G = shoreline closeness (1 right on beach),
	// B = calm multiplier, A = deep trench factor (1 in rare abyssal ocean trenches, 0 elsewhere)
	v_coast_data = COLOR;
	float calm = mix(0.20, 1.0, COLOR.b);
	float wf = 0.0;
	float wb = 0.0;
	float h = total_surface_height(wp.xz, u_time, u_wave_amp, calm, wf, wb);

	vec2 horiz = gerstner_horizontal_offset(wp.xz, u_time, u_wave_amp, calm);
	VERTEX.xz += horiz;
	VERTEX.y += h;

	v_wave_h = h;
	v_hull_wake_foam = wf;
	v_hull_wake_bubbles = wb;
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;

	// Analytical finite-difference normal including multiscale Gerstner waves & Kelvin trajectory wake
	float eps = 0.35;
	float d1 = 0.0;
	float d2 = 0.0;
	float hx = total_surface_height(wp.xz + vec2(eps, 0.0), u_time, u_wave_amp, calm, d1, d2);
	float hz = total_surface_height(wp.xz + vec2(0.0, eps), u_time, u_wave_amp, calm, d1, d2);
	NORMAL = normalize(vec3(h - hx, eps, h - hz));
}

void fragment() {
	float shallow = clamp(v_coast_data.r, 0.0, 1.0);
	float shore = clamp(v_coast_data.g, 0.0, 1.0);
	float trench = clamp(v_coast_data.a, 0.0, 1.0);
	vec2 p = v_world_pos.xz;

	// Multiscale normal perturbation (medium wind ripples + fine capillary surface facets)
	vec2 uv_r1 = p * 0.42 + vec2(u_time * 0.38, -u_time * 0.27);
	vec2 uv_r2 = p * 0.88 + vec2(-u_time * 0.51, u_time * 0.44);
	float n1 = value_noise(uv_r1 * 3.2) - 0.5;
	float n2 = value_noise(uv_r2 * 4.5) - 0.5;
	float mr1 = sin(p.x * 1.45 + u_time * 2.1 + cos(p.y * 1.12 - u_time * 1.4) * 1.5) + n1 * 0.85;
	float mr2 = cos(p.y * 1.65 - u_time * 1.8 + sin(p.x * 1.22 + u_time * 1.2) * 1.3) + n2 * 0.85;
	vec3 ripple_n = normalize(vec3(mr1 * 0.11, 1.0, mr2 * 0.11));
	vec3 surf_n = normalize(mix(NORMAL, ripple_n, 0.42));

	// Reconstruct real optical underwater depth from DEPTH_TEXTURE
	float raw_depth = texture(DEPTH_TEXTURE, SCREEN_UV).r;
	vec3 ndc = vec3(SCREEN_UV * 2.0 - 1.0, raw_depth);
	vec4 view_pos = INV_PROJECTION_MATRIX * vec4(ndc, 1.0);
	view_pos.xyz /= max(0.0001, view_pos.w);
	float scene_linear_depth = -view_pos.z;
	float surface_linear_depth = -VERTEX.z;
	float optical_depth = max(0.0, scene_linear_depth - surface_linear_depth);

	// Combine real vertical water column depth with coastal bathymetry & rare abyssal trenches
	float bathy_depth = mix(3.8, 0.35, shallow) + trench * 5.5;
	float effective_depth = min(optical_depth, bathy_depth * 1.45);

	// Screen-space refraction distorted by actual wave surface normal
	vec2 refract_offset = surf_n.xz * clamp(effective_depth * 0.022, 0.002, 0.045);
	vec2 refracted_uv = clamp(SCREEN_UV + refract_offset, vec2(0.002), vec2(0.998));
	float refr_raw_depth = texture(DEPTH_TEXTURE, refracted_uv).r;
	vec4 refr_view = INV_PROJECTION_MATRIX * vec4(refracted_uv * 2.0 - 1.0, refr_raw_depth, 1.0);
	refr_view.xyz /= max(0.0001, refr_view.w);
	if (-refr_view.z < surface_linear_depth) {
		refracted_uv = SCREEN_UV;
	}
	vec3 seabed_refracted = texture(SCREEN_TEXTURE, refracted_uv).rgb;

	// Animated dual-layer underwater sunlight caustics projected onto the visible seabed
	float c1 = sin(p.x * 0.86 + u_time * 1.65 + sin(p.y * 0.58 - u_time * 1.10) * 1.7);
	float c2 = cos(p.y * 0.96 - u_time * 1.45 + cos(p.x * 0.64 + u_time * 0.98) * 1.6);
	float c3 = sin((p.x - p.y) * 0.72 + u_time * 1.95 + value_noise(p * 0.45) * 2.2);
	float caustic_net = pow(clamp((c1 * c2 + c3 * 0.38) * 0.44 + 0.53, 0.0, 1.0), 3.4);
	float caustic_atten = exp(-effective_depth * 0.38) * (0.30 + shallow * 0.70) * (1.0 - trench * 0.8);
	seabed_refracted += u_sun_color * mix(u_shallow_color, vec3(0.90, 1.0, 0.98), 0.55) * caustic_net * caustic_atten * 0.42;

	// Beer-Lambert physically plausible RGB light absorption & depth-dependent turquoise-to-abyssal transition
	vec3 absorption_coeff = vec3(0.52, 0.15, 0.09);
	vec3 transmittance = exp(-effective_depth * absorption_coeff);

	vec3 open_water_col = mix(u_deep_color, u_abyss_color, smoothstep(0.15, 0.88, trench));
	vec3 volume_scatter_col = mix(open_water_col, u_mid_color, smoothstep(0.0, 0.55, shallow) * (1.0 - trench * 0.7));
	volume_scatter_col = mix(volume_scatter_col, u_shallow_color, smoothstep(0.35, 0.95, shallow));

	// Subsurface scattering approximation: emerald-turquoise glow through backlit wave crests
	vec3 view_dir = normalize(CAMERA_POSITION_WORLD - v_world_pos);
	vec3 sun_n = normalize(u_sun_dir);
	float sun_backlight = pow(clamp(dot(view_dir, -sun_n + surf_n * 0.45), 0.0, 1.0), 2.6);
	float crest_factor = smoothstep(0.02, 0.28, v_wave_h);
	vec3 sss_glow = vec3(0.05, 0.34, 0.30) * (crest_factor * (0.45 + 0.55 * sun_backlight)) * (1.0 - trench * 0.5);

	// Blend refracted underwater seabed with water column scattering via Beer-Lambert transmittance
	float water_clarity = clamp(transmittance.g * (0.52 + shallow * 0.38) * (1.0 - trench * 0.55), 0.08, 0.84);
	vec3 water_col = mix(volume_scatter_col, seabed_refracted * mix(vec3(1.0), u_shallow_color * 1.25, 0.42), water_clarity);
	water_col += sss_glow;

	// Sub-surface aerated micro-bubble turquoise-cyan trail along the ship's trajectory
	float bubble_noise = fbm3(p * 2.4 - vec2(u_time * 0.6, u_time * 0.4));
	float bubbles = v_hull_wake_bubbles * smoothstep(0.28, 0.78, bubble_noise);
	water_col = mix(water_col, mix(u_shallow_color, u_foam_color, 0.52), bubbles * 0.58);

	// Physical Schlick Fresnel sky reflection
	float ndotv = clamp(dot(surf_n, view_dir), 0.0, 1.0);
	float fresnel = 0.02 + 0.98 * pow(1.0 - ndotv, 4.2);
	vec3 sky_refl = mix(u_sky_reflect_color * 0.88, u_sky_reflect_color * 1.08, clamp(surf_n.y, 0.0, 1.0));
	water_col = mix(water_col, sky_refl, fresnel * 0.62);

	// Natural irregular cellular foam (NEVER a continuous painted white ribbon!)
	float f_macro = fbm3(p * 1.15 + vec2(u_time * 0.35, -u_time * 0.28));
	float f_micro = value_noise(p * 4.8 - vec2(u_time * 0.85, u_time * 0.65));
	float cellular_mask = clamp(f_macro * 0.65 + f_micro * 0.35, 0.0, 1.0);

	// Shoreline lapping surf
	float foam_wave = sin(shore * 17.0 - u_time * 2.9 + f_macro * 4.2);
	float foam_ring = smoothstep(0.35, 0.90, shore) * smoothstep(0.24, 0.82, foam_wave * 0.5 + 0.5) * smoothstep(0.28, 0.75, cellular_mask);
	float foam_edge = smoothstep(0.84, 0.99, shore) * (0.55 + cellular_mask * 0.45);

	// Open-sea whitecaps on steep crests
	float crest_foam = smoothstep(0.16, 0.31, v_wave_h) * smoothstep(0.42, 0.82, cellular_mask) * (1.0 - shallow * 0.65) * clamp(u_wave_amp * 0.72, 0.0, 1.0);

	// Irregular lacy ship wake foam along Kelvin arms & turbulent trajectory
	float wake_erosion = smoothstep(1.0 - v_hull_wake_foam * 0.92, 1.02 - v_hull_wake_foam * 0.45, cellular_mask);
	float hull_foam = clamp(v_hull_wake_foam * wake_erosion * (0.65 + f_micro * 0.55), 0.0, 1.0);

	float foam = clamp(max(max(foam_edge, foam_ring * 0.85), hull_foam) + crest_foam * 0.65, 0.0, 1.0);

	// Crisp sun specular highlights dancing across wave facets
	vec3 half_v = normalize(view_dir + sun_n);
	float spec_broad = pow(max(dot(surf_n, half_v), 0.0), 48.0) * 0.26;
	float spec_sparkle = pow(max(dot(surf_n, half_v), 0.0), 240.0) * (1.15 + caustic_net * 0.75);

	vec3 final_col = mix(water_col, u_foam_color, foam);
	final_col += u_sun_color * (spec_broad + spec_sparkle) * (1.0 - foam * 0.80);

	ALBEDO = clamp(final_col, vec3(0.0), vec3(1.12));
	ROUGHNESS = mix(0.06, 0.76, foam);
	METALLIC = mix(0.04, 0.0, foam);
	SPECULAR = mix(0.55, 0.20, foam);
	ALPHA = 1.0;
}
