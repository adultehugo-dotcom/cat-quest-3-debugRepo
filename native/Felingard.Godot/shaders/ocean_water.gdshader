shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, diffuse_burley, specular_schlick_ggx;

uniform float u_time = 0.0;
uniform float u_wave_amp = 1.0;
uniform vec3 u_shallow_color : source_color = vec3(0.14, 0.78, 0.76);
uniform vec3 u_mid_color : source_color = vec3(0.05, 0.44, 0.62);
uniform vec3 u_deep_color : source_color = vec3(0.02, 0.16, 0.30);
uniform vec3 u_foam_color : source_color = vec3(0.92, 0.96, 0.99);
uniform vec3 u_sky_reflect_color : source_color = vec3(0.62, 0.84, 0.98);
uniform vec3 u_sun_color : source_color = vec3(1.0, 0.94, 0.80);
uniform vec3 u_sun_dir = vec3(0.35, 0.85, -0.35);

// Real-time ship hull interaction state: xy = (ship.X, ship.Z), z = ship.Angle, w = ship.WakeIntensity (0..1)
uniform vec4 u_ship_state = vec4(0.0, 0.0, 0.0, 0.0);

varying vec3 v_world_pos;
varying vec4 v_coast_data;
varying float v_wave_h;
varying float v_hull_wake_foam;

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

    return (w1 + w2 + w3 + w4 + w5 + w6) * 0.145 * amp;
}

// Evaluates physical Kelvin bow-wave displacement, hull trough depression, and wake foam factor
vec2 eval_ship_hull_interaction(vec2 world_xz, float t) {
    float wake_int = clamp(u_ship_state.w, 0.0, 1.0);
    vec2 d = world_xz - u_ship_state.xy;
    float dist2 = dot(d, d);
    if (dist2 > 780.0) {
        return vec2(0.0, 0.0);
    }

    float c = cos(u_ship_state.z);
    float s = sin(u_ship_state.z);
    // Transform world delta into ship-local coordinates:
    // local_x = starboard (+X), local_z = aft (+Z, so bow is at -3.6 and stern is at +3.6)
    float local_x = d.x * c - d.y * s;
    float local_z = d.x * s + d.y * c;

    // 1. Hull footprint water displacement depression (prevents water clipping inside lower deck)
    float hull_env = exp(-(local_x * local_x) / 3.8 - (local_z * local_z) / 14.5);
    float hull_depression = -0.18 * hull_env;

    if (wake_int < 0.03) {
        return vec2(hull_depression, hull_env * 0.22);
    }

    // 2. Kelvin V-shaped bow wave crest (diverging from bow at local_z = -3.7)
    float z_from_bow = local_z + 3.75;
    float bow_disp = 0.0;
    float wake_foam = 0.0;

    if (z_from_bow > -1.2 && z_from_bow < 24.0) {
        float spread = max(0.65, 1.15 + max(0.0, z_from_bow) * 0.44);
        float arm_dist = abs(abs(local_x) - spread);
        float decay_z = exp(-max(0.0, z_from_bow) * 0.11);
        float kelvin_crest = exp(-(arm_dist * arm_dist) / (0.62 + max(0.0, z_from_bow) * 0.08)) * decay_z;
        float kelvin_ripple = cos(arm_dist * 2.6 - t * 6.5) * exp(-(arm_dist * arm_dist) / 2.2) * decay_z;
        bow_disp = (kelvin_crest * 0.24 + kelvin_ripple * 0.09) * wake_int;
        wake_foam += kelvin_crest * 0.88 * wake_int;
    }

    // 3. Turbulent stern wake trough & churning foam trail behind stern (local_z > 3.2)
    float z_from_stern = local_z - 3.2;
    if (z_from_stern > -0.5 && z_from_stern < 26.0) {
        float trail_half_w = 1.45 + max(0.0, z_from_stern) * 0.22;
        float center_env = exp(-(local_x * local_x) / (trail_half_w * trail_half_w)) * exp(-max(0.0, z_from_stern) * 0.095);
        float churn = sin(z_from_stern * 2.1 - t * 8.5 + sin(local_x * 3.2) * 1.4);
        bow_disp += (-0.08 + 0.06 * churn) * center_env * wake_int;
        wake_foam += center_env * (0.62 + 0.38 * churn) * wake_int;
    }

    return vec2(hull_depression + bow_disp, clamp(wake_foam, 0.0, 1.0));
}

float total_surface_height(vec2 p, float t, float amp, float calm, out float out_wake_foam) {
    float base_h = gerstner_wave_height(p, t, amp) * calm;
    vec2 ship_fx = eval_ship_hull_interaction(p, t);
    out_wake_foam = ship_fx.y;
    return base_h + ship_fx.x * calm;
}

void vertex() {
    vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    // R = shallow factor (1 near coast, 0 far), G = shoreline closeness (1 right on beach), B = calm multiplier
    v_coast_data = COLOR;
    float calm = mix(0.22, 1.0, COLOR.b);
    float wf = 0.0;
    float h = total_surface_height(wp.xz, u_time, u_wave_amp, calm, wf);
    VERTEX.y += h;
    v_wave_h = h;
    v_hull_wake_foam = wf;
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;

    // Analytical finite-difference normal including Gerstner waves & Kelvin bow wake
    float eps = 0.45;
    float dummy1 = 0.0;
    float dummy2 = 0.0;
    float hx = total_surface_height(wp.xz + vec2(eps, 0.0), u_time, u_wave_amp, calm, dummy1);
    float hz = total_surface_height(wp.xz + vec2(0.0, eps), u_time, u_wave_amp, calm, dummy2);
    NORMAL = normalize(vec3(h - hx, eps, h - hz));
}

void fragment() {
    float shallow = clamp(v_coast_data.r, 0.0, 1.0);
    float shore = clamp(v_coast_data.g, 0.0, 1.0);
    vec2 p = v_world_pos.xz;

    // Fine animated micro-ripples perturbing wave normal for sparkling Forward+ water
    float mr1 = sin(p.x * 1.55 + u_time * 2.2 + cos(p.y * 1.15 - u_time * 1.5) * 1.4);
    float mr2 = cos(p.y * 1.75 - u_time * 1.9 + sin(p.x * 1.25 + u_time * 1.3) * 1.2);
    vec3 ripple_n = normalize(vec3(mr1 * 0.12, 1.0, mr2 * 0.12));
    vec3 surf_n = normalize(mix(NORMAL, ripple_n, 0.40));

    // Depth-graded crystalline water absorption + emerald subsurface scattering on wave crests
    vec3 water_col = mix(u_deep_color, u_mid_color, smoothstep(0.0, 0.52, shallow));
    water_col = mix(water_col, u_shallow_color, smoothstep(0.38, 0.96, shallow));

    float crest_sss = smoothstep(0.04, 0.28, v_wave_h) * (1.0 - shallow * 0.5);
    water_col += vec3(0.04, 0.24, 0.22) * crest_sss;

    // Dual-layer sunlit dancing caustics (brightest over sandy shallow reefs)
    float c1 = sin(p.x * 0.82 + u_time * 1.75 + sin(p.y * 0.56 - u_time * 1.15) * 1.6);
    float c2 = cos(p.y * 0.94 - u_time * 1.55 + cos(p.x * 0.62 + u_time * 1.05) * 1.5);
    float c3 = sin((p.x - p.y) * 0.68 + u_time * 2.05);
    float caustic_net = pow(clamp((c1 * c2 + c3 * 0.35) * 0.42 + 0.52, 0.0, 1.0), 3.2);
    water_col += mix(u_shallow_color, vec3(0.88, 1.0, 0.98), 0.55) * caustic_net * (0.14 + shallow * 0.34);

    // Physical Fresnel sky reflection at grazing viewing angles
    vec3 view_dir = normalize(CAMERA_POSITION_WORLD - v_world_pos);
    float ndotv = clamp(dot(surf_n, view_dir), 0.0, 1.0);
    float fresnel = pow(1.0 - ndotv, 3.6);
    water_col = mix(water_col, u_sky_reflect_color, fresnel * 0.56);

    // Crisp sun specular glints dancing across wave facets
    vec3 sun_n = normalize(u_sun_dir);
    vec3 half_v = normalize(view_dir + sun_n);
    float spec_broad = pow(max(dot(surf_n, half_v), 0.0), 38.0) * 0.30;
    float spec_sparkle = pow(max(dot(surf_n, half_v), 0.0), 190.0) * (1.05 + caustic_net * 0.85);

    // Organic frothy shoreline waves + open-sea wind whitecaps + Kelvin hull wake foam
    float foam_noise = sin(p.x * 1.15 + p.y * 0.95 + u_time * 1.4) * 0.5 + 0.5;
    float foam_wave = sin(shore * 18.0 - u_time * 3.2 + foam_noise * 2.4);
    float foam_ring = smoothstep(0.36, 0.90, shore) * smoothstep(0.18, 0.78, foam_wave * 0.5 + 0.5);
    float foam_edge = smoothstep(0.83, 0.99, shore) * (0.72 + foam_noise * 0.28);
    float crest_foam = smoothstep(0.15, 0.29, v_wave_h) * (0.45 + foam_noise * 0.55) * (1.0 - shallow * 0.7) * clamp(u_wave_amp * 0.75, 0.0, 1.0);
    float hull_foam = clamp(v_hull_wake_foam * (0.70 + foam_noise * 0.45), 0.0, 1.0);
    float foam = clamp(max(max(foam_edge, foam_ring * 0.86), hull_foam) + crest_foam * 0.65, 0.0, 1.0);

    vec3 final_col = mix(water_col, u_foam_color, foam);
    final_col += u_sun_color * (spec_broad + spec_sparkle) * (1.0 - foam * 0.75);

    ALBEDO = clamp(final_col, vec3(0.0), vec3(1.18));
    ROUGHNESS = mix(0.08, 0.72, foam);
    METALLIC = mix(0.07, 0.0, foam);

    // Crystal-clear transparency in shallow reefs & beaches revealing seabed, corals, fish & Nessie!
    float base_alpha = mix(0.86, 0.42, shallow);
    base_alpha = mix(base_alpha, 0.20, smoothstep(0.75, 1.0, shore));
    ALPHA = clamp(max(base_alpha + fresnel * 0.22, foam * 0.94), 0.18, 0.97);
}
