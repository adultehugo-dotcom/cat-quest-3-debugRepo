shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

uniform float u_time = 0.0;
uniform vec3 u_color_a : source_color = vec3(0.40, 0.85, 1.0);
uniform vec3 u_color_b : source_color = vec3(0.61, 0.40, 1.0);
uniform float u_sealed = 0.0;

void fragment() {
    vec2 centered = UV * 2.0 - 1.0;
    float dist = length(centered);
    float angle = atan(centered.y, centered.x);

    float swirl = sin(angle * 4.0 + dist * 9.0 - u_time * 3.4) * 0.5 + 0.5;
    float rings = sin(dist * 15.0 - u_time * 4.2) * 0.5 + 0.5;
    float core = smoothstep(0.95, 0.15, dist);
    float edge_glow = smoothstep(1.0, 0.65, dist) * smoothstep(0.45, 0.92, dist);

    vec3 col = mix(u_color_b, u_color_a, swirl * 0.65 + rings * 0.35);
    col += vec3(0.9, 0.95, 1.0) * smoothstep(0.32, 0.0, dist) * 0.65;
    col = mix(col, vec3(0.42, 0.55, 0.85) * 0.75, u_sealed * 0.55);

    float alpha = clamp((core * 0.78 + edge_glow * 0.55) * (0.72 + swirl * 0.28), 0.0, 0.94);
    if (dist > 0.98) {
        alpha = 0.0;
    }

    ALBEDO = col * 1.45;
    ALPHA = alpha;
}
