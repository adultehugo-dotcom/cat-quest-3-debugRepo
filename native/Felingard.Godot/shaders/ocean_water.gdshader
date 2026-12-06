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

varying vec3 v_world_pos;
varying vec4 v_coast_data;
varying float v_wave_h;

// Synchronized 1:1 with ShipPhysics.SampleOceanWave so the grand galleon rides these exact waves!
float wave_height(vec2 p, float t, float amp) {
    float w1 = sin(p.x * 0.14 + t * 1.25) * cos(p.y * 0.11 + t * 0.95);
    float w2 = sin((p.x * 0.25 - p.y * 0.21) + t * 1.75) * 0.58;
    float w3 = cos((p.x * 0.09 + p.y * 0.19) - t * 0.80) * 0.48;
    float w4 = sin((p.x * 0.42 + p.y * 0.34) + t * 2.45) * 0.18;
    return (w1 + w2 + w3 + w4) * 0.145 * amp;
}

void vertex() {
    vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    // R = shallow factor (1 near coast, 0 far), G = shoreline closeness (1 right on beach), B = calm multiplier
    v_coast_data = COLOR;
    float calm = mix(0.22, 1.0, COLOR.b);
    float h = wave_height(wp.xz, u_time, u_wave_amp) * calm;
    VERTEX.y += h;
    v_wave_h = h;
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;

    // Analytical finite-difference normal for crisp semi-realistic wave reflections
    float eps = 0.48;
    float hx = wave_height(wp.xz + vec2(eps, 0.0), u_time, u_wave_amp) * calm;
    float hz = wave_height(wp.xz + vec2(0.0, eps), u_time, u_wave_amp) * calm;
    NORMAL = normalize(vec3(h - hx, eps, h - hz));
}

void fragment() {
    float shallow = clamp(v_coast_data.r, 0.0, 1.0);
    float shore = clamp(v_coast_data.g, 0.0, 1.0);
    vec2 p = v_world_pos.xz;

    // Fine animated micro-ripples perturbing wave normal for semi-realistic sparkling water
    float mr1 = sin(p.x * 1.55 + u_time * 2.2 + cos(p.y * 1.15 - u_time * 1.5) * 1.4);
    float mr2 = cos(p.y * 1.75 - u_time * 1.9 + sin(p.x * 1.25 + u_time * 1.3) * 1.2);
    vec3 ripple_n = normalize(vec3(mr1 * 0.11, 1.0, mr2 * 0.11));
    vec3 surf_n = normalize(mix(NORMAL, ripple_n, 0.42));

    // Depth-graded crystalline water absorption (clear turquoise shallows -> rich sapphire deep sea)
    vec3 water_col = mix(u_deep_color, u_mid_color, smoothstep(0.0, 0.52, shallow));
    water_col = mix(water_col, u_shallow_color, smoothstep(0.38, 0.96, shallow));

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
    water_col = mix(water_col, u_sky_reflect_color, fresnel * 0.54);

    // Crisp sun specular glints dancing across wave facets
    vec3 sun_n = normalize(u_sun_dir);
    vec3 half_v = normalize(view_dir + sun_n);
    float spec_broad = pow(max(dot(surf_n, half_v), 0.0), 36.0) * 0.28;
    float spec_sparkle = pow(max(dot(surf_n, half_v), 0.0), 180.0) * (0.95 + caustic_net * 0.8);

    // Organic frothy shoreline waves + open-sea wind whitecaps on tall crests
    float foam_noise = sin(p.x * 1.15 + p.y * 0.95 + u_time * 1.4) * 0.5 + 0.5;
    float foam_wave = sin(shore * 18.0 - u_time * 3.2 + foam_noise * 2.4);
    float foam_ring = smoothstep(0.36, 0.90, shore) * smoothstep(0.18, 0.78, foam_wave * 0.5 + 0.5);
    float foam_edge = smoothstep(0.83, 0.99, shore) * (0.72 + foam_noise * 0.28);
    float crest_foam = smoothstep(0.16, 0.30, v_wave_h) * (0.45 + foam_noise * 0.55) * (1.0 - shallow * 0.7) * clamp(u_wave_amp * 0.72, 0.0, 1.0);
    float foam = clamp(max(foam_edge, foam_ring * 0.86) + crest_foam * 0.65, 0.0, 1.0);

    vec3 final_col = mix(water_col, u_foam_color, foam);
    final_col += u_sun_color * (spec_broad + spec_sparkle) * (1.0 - foam * 0.75);

    ALBEDO = clamp(final_col, vec3(0.0), vec3(1.15));
    ROUGHNESS = mix(0.09, 0.72, foam);
    METALLIC = mix(0.06, 0.0, foam);

    // Crystal-clear transparency in shallow reefs & beaches revealing seabed, corals, fish & Nessie!
    float base_alpha = mix(0.84, 0.42, shallow);
    base_alpha = mix(base_alpha, 0.20, smoothstep(0.75, 1.0, shore));
    ALPHA = clamp(max(base_alpha + fresnel * 0.22, foam * 0.92), 0.18, 0.96);
}
