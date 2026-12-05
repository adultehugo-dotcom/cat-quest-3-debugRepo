shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;

uniform float u_time = 0.0;
uniform float u_wave_amp = 1.0;
uniform vec3 u_shallow_color : source_color = vec3(0.16, 0.73, 0.71);
uniform vec3 u_mid_color : source_color = vec3(0.07, 0.43, 0.62);
uniform vec3 u_deep_color : source_color = vec3(0.03, 0.18, 0.33);
uniform vec3 u_foam_color : source_color = vec3(0.84, 0.90, 0.93);
uniform vec3 u_sun_color : source_color = vec3(1.0, 0.95, 0.85);
uniform vec3 u_sun_dir = vec3(0.35, 0.85, -0.35);

varying vec3 v_world_pos;
varying vec4 v_coast_data;

float wave_height(vec2 p, float t, float amp) {
    float w1 = sin(p.x * 0.19 + t * 1.35) * cos(p.y * 0.15 + t * 1.05);
    float w2 = sin((p.x * 0.34 - p.y * 0.27) + t * 1.95) * 0.55;
    float w3 = cos((p.x * 0.11 + p.y * 0.23) - t * 0.85) * 0.45;
    return (w1 + w2 + w3) * 0.095 * amp;
}

void vertex() {
    vec3 wp = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
    // R = shallow factor (1 near coast, 0 far), G = shoreline closeness (1 right on beach), B = calm multiplier
    v_coast_data = COLOR;
    float calm = mix(0.28, 1.0, COLOR.b);
    float h = wave_height(wp.xz, u_time, u_wave_amp) * calm;
    VERTEX.y += h;
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;

    // Approximate wave normal via finite differences
    float eps = 0.45;
    float hx = wave_height(wp.xz + vec2(eps, 0.0), u_time, u_wave_amp) * calm;
    float hz = wave_height(wp.xz + vec2(0.0, eps), u_time, u_wave_amp) * calm;
    vec3 n = normalize(vec3(h - hx, eps, h - hz));
    NORMAL = n;
}

void fragment() {
    float shallow = clamp(v_coast_data.r, 0.0, 1.0);
    float shore = clamp(v_coast_data.g, 0.0, 1.0);

    // Layered sea color from deep -> mid -> vibrant shallow turquoise
    vec3 base_col = mix(u_deep_color, u_mid_color, smoothstep(0.0, 0.55, shallow));
    base_col = mix(base_col, u_shallow_color, smoothstep(0.42, 0.96, shallow));

    // Stylized hand-painted ripple bands & sparkling caustics
    vec2 p = v_world_pos.xz;
    float r1 = sin(p.x * 0.62 + u_time * 1.6 + sin(p.y * 0.42 - u_time * 1.1) * 1.3);
    float r2 = cos(p.y * 0.74 - u_time * 1.45 + cos(p.x * 0.38 + u_time * 0.9) * 1.1);
    float caustic = smoothstep(0.52, 0.98, (r1 * r2) * 0.5 + 0.5);
    base_col += u_shallow_color * caustic * (0.09 + shallow * 0.14);

    // Animated shoreline foam rings pulsing softly onto every beach
    float foam_wave = sin(shore * 16.0 - u_time * 3.1 + sin(p.x * 0.5 + p.y * 0.5) * 1.2);
    float foam_ring = smoothstep(0.45, 0.88, shore) * smoothstep(0.12, 0.75, foam_wave * 0.5 + 0.5);
    float foam_edge = smoothstep(0.84, 0.99, shore);
    float open_crest = smoothstep(0.76, 0.98, r1 * 0.5 + 0.5) * (1.0 - shallow) * clamp((u_wave_amp - 0.8) * 0.45, 0.0, 0.55);
    float foam = clamp(max(foam_edge, foam_ring * 0.85) + open_crest, 0.0, 1.0);

    // Sun specular sparkle
    vec3 view_dir = normalize(CAMERA_POSITION_WORLD - v_world_pos);
    vec3 sun_n = normalize(u_sun_dir);
    vec3 half_v = normalize(view_dir + sun_n);
    float spec = pow(max(dot(vec3(0.0, 1.0, 0.0), half_v), 0.0), 48.0) * (0.4 + caustic * 0.6);

    vec3 col = mix(base_col, u_foam_color, foam);
    col += u_sun_color * spec * 0.35;

    ALBEDO = clamp(col, vec3(0.0), vec3(1.0));
    ROUGHNESS = mix(0.22, 0.78, foam);
    METALLIC = 0.04;
    ALPHA = mix(0.95, 0.82, shore * 0.45);
}
