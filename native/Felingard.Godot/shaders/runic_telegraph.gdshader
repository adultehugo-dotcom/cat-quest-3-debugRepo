shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled;

// Carved ancient runic ground telegraph & spell seal shader (circle, ring, cone, line)
// Crisp, high-contrast procedural Futhark-style rune ring + sacred geometry + glowing charge front
uniform vec4 u_color : source_color = vec4(1.0, 0.28, 0.22, 1.0);
uniform vec4 u_accent_color : source_color = vec4(1.0, 0.88, 0.45, 1.0);
uniform float u_progress : hint_range(0.0, 1.0) = 0.45;
uniform int u_shape = 0; // 0 = circle, 1 = ring, 2 = cone, 3 = line
uniform float u_inner_ratio : hint_range(0.0, 0.95) = 0.45;
uniform float u_arc_angle : hint_range(0.15, 6.28318) = 1.25;
uniform float u_aspect : hint_range(0.1, 16.0) = 1.0; // length / width for line shape
uniform float u_spin_speed = 0.45;
uniform float u_is_player_spell = 0.0;

float hash11(float p) {
    p = fract(p * 0.1031);
    p *= p + 33.33;
    p *= p + p;
    return fract(p);
}

// Distance to a 2D line segment ab
float sd_segment(vec2 p, vec2 a, vec2 b) {
    vec2 pa = p - a;
    vec2 ba = b - a;
    float h = clamp(dot(pa, ba) / max(dot(ba, ba), 0.0001), 0.0, 1.0);
    return length(pa - ba * h);
}

// Procedural Elder-Futhark-style ancient rune glyph inside local cell uv in [0, 1]^2
float ancient_rune_glyph(vec2 uv, float glyph_id) {
    vec2 g = uv * 2.0 - 1.0; // [-1, 1]
    float d = 10.0;
    float h1 = hash11(glyph_id * 13.7 + 1.1);
    float h2 = hash11(glyph_id * 29.3 + 4.7);
    float h3 = hash11(glyph_id * 53.1 + 9.2);

    // Primary vertical or twin stave
    if (h1 < 0.72) {
        d = min(d, sd_segment(g, vec2(0.0, -0.78), vec2(0.0, 0.78)));
    } else {
        d = min(d, sd_segment(g, vec2(-0.42, -0.76), vec2(-0.42, 0.76)));
        d = min(d, sd_segment(g, vec2(0.42, -0.76), vec2(0.42, 0.76)));
    }

    // Upper diagonal / chevron arm
    if (h2 < 0.35) {
        d = min(d, sd_segment(g, vec2(0.0, 0.72), vec2(0.58, 0.12)));
    } else if (h2 < 0.68) {
        d = min(d, sd_segment(g, vec2(-0.55, 0.25), vec2(0.0, 0.74)));
        d = min(d, sd_segment(g, vec2(0.0, 0.74), vec2(0.55, 0.25)));
    } else {
        d = min(d, sd_segment(g, vec2(-0.48, 0.62), vec2(0.52, -0.18)));
    }

    // Lower branch / crossbar
    if (h3 < 0.35) {
        d = min(d, sd_segment(g, vec2(0.0, 0.05), vec2(-0.56, -0.52)));
    } else if (h3 < 0.70) {
        d = min(d, sd_segment(g, vec2(-0.52, -0.05), vec2(0.52, 0.18)));
    } else {
        d = min(d, sd_segment(g, vec2(-0.42, -0.68), vec2(0.48, 0.08)));
        d = min(d, sd_segment(g, vec2(0.0, -0.72), vec2(0.48, -0.22)));
    }

    return 1.0 - smoothstep(0.075, 0.145, d);
}

// Regular N-pointed sacred star polygon contour
float star_geometry(vec2 p, float r, float points, float rot) {
    float a = atan(p.x, p.y) + rot;
    float sector = 6.2831853 / points;
    float local_a = mod(a + sector * 0.5, sector) - sector * 0.5;
    float poly_d = length(p) * cos(local_a);
    return 1.0 - smoothstep(0.008, 0.024, abs(poly_d - r));
}

void fragment() {
    float t = TIME;
    vec2 p = UV * 2.0 - 1.0; // [-1, 1], +p.y maps to local +Z
    float dist = length(p);
    float ang = atan(p.x, p.y); // 0 along local +Z

    float mask = 0.0;
    float border = 0.0;
    float runes = 0.0;
    float geometry = 0.0;
    float charged = 0.0;
    float wave_front = 0.0;

    if (u_shape == 3) {
        // === CARVED RUNIC CORRIDOR LINE ===
        float x = abs(p.x);       // 0 at center, 1 at side rails
        float y = UV.y;           // 0 at origin, 1 at far tip
        mask = step(x, 1.0) * step(0.0, y) * step(y, 1.0);
        if (mask < 0.5) discard;

        // Crisp side rails & tip cap + inner parallel carved line
        float edge_x = 1.0 - smoothstep(0.04, 0.085, 1.0 - x);
        float inner_rail = 1.0 - smoothstep(0.015, 0.045, abs(x - 0.78));
        float tip_cap = (1.0 - smoothstep(0.012, 0.032, 1.0 - y)) + (1.0 - smoothstep(0.012, 0.032, y));
        border = clamp(edge_x + inner_rail * 0.55 + tip_cap * 0.9, 0.0, 1.0);

        // Repeating ancient chevrons & carved side-runes marching down the corridor
        float seg_count = max(3.0, floor(u_aspect * 2.2));
        float sy = fract(y * seg_count - t * 0.65);
        float chev_d = abs(sy - 0.52 - (1.0 - x) * 0.24);
        geometry = (1.0 - smoothstep(0.025, 0.075, chev_d)) * step(x, 0.74);

        // Ancient glyphs carved along both side channels
        float rune_idx = floor(y * seg_count * 1.4);
        vec2 r_uv = vec2(fract((x - 0.78) / 0.20), fract(y * seg_count * 1.4));
        if (x > 0.78 && x < 0.97) {
            runes = ancient_rune_glyph(r_uv, rune_idx + (p.x > 0.0 ? 17.0 : 3.0));
        }
        // Center spine runes
        if (x < 0.22) {
            vec2 c_uv = vec2((p.x + 0.22) / 0.44, fract(y * seg_count));
            runes = max(runes, ancient_rune_glyph(c_uv, floor(y * seg_count) + 41.0) * 0.85);
        }

        charged = 1.0 - smoothstep(u_progress - 0.025, u_progress + 0.015, y);
        wave_front = 1.0 - smoothstep(0.0, 0.055, abs(y - u_progress));
    } else if (u_shape == 2) {
        // === CARVED RUNIC CONE WEDGE ===
        float half_arc = u_arc_angle * 0.5;
        float a_abs = abs(ang);
        if (dist > 1.0 || a_abs > half_arc) discard;
        mask = 1.0;

        float outer_rim = 1.0 - smoothstep(0.018, 0.042, 1.0 - dist);
        float inner_arc = 1.0 - smoothstep(0.008, 0.022, abs(dist - 0.80));
        float mid_arc = 1.0 - smoothstep(0.008, 0.020, abs(dist - 0.46));
        float side_dist = sin(max(0.0, half_arc - a_abs)) * dist;
        float side_rail = 1.0 - smoothstep(0.018, 0.045, side_dist);
        border = clamp(outer_rim + side_rail + inner_arc * 0.65, 0.0, 1.0);

        // Radial divider spokes
        float spoke_a = mod(ang + 0.26, 0.52) - 0.26;
        float spokes = (1.0 - smoothstep(0.008, 0.022, abs(spoke_a) * dist)) * step(0.18, dist);
        geometry = clamp(mid_arc * 0.8 + spokes * 0.55, 0.0, 1.0);

        // Carved runic arc band between r = 0.81 and r = 0.95
        if (dist > 0.805 && dist < 0.96) {
            float cell_n = 18.0;
            float ua = (ang + 3.14159265) / 6.2831853 * cell_n;
            vec2 r_uv = vec2(fract(ua), (dist - 0.805) / 0.155);
            runes = ancient_rune_glyph(r_uv, floor(ua) + 11.0);
        } else if (dist > 0.48 && dist < 0.64) {
            float cell_n = 12.0;
            float ua = (ang + 3.14159265) / 6.2831853 * cell_n;
            vec2 r_uv = vec2(fract(ua), (dist - 0.48) / 0.16);
            runes = ancient_rune_glyph(r_uv, floor(ua) + 29.0) * 0.85;
        }

        charged = 1.0 - smoothstep(u_progress - 0.025, u_progress + 0.015, dist);
        wave_front = 1.0 - smoothstep(0.0, 0.045, abs(dist - u_progress));
    } else if (u_shape == 1) {
        // === CARVED RUNIC HOLLOW RING (SAFE CENTER INSIDE u_inner_ratio) ===
        if (dist > 1.0 || dist < u_inner_ratio) discard;
        mask = 1.0;

        float band_w = max(0.08, 1.0 - u_inner_ratio);
        float band_t = (dist - u_inner_ratio) / band_w; // 0 at inner rim -> 1 at outer rim

        float outer_rim = 1.0 - smoothstep(0.02, 0.048, 1.0 - dist);
        float inner_rim = 1.0 - smoothstep(0.02, 0.048, dist - u_inner_ratio);
        float mid_ring = 1.0 - smoothstep(0.015, 0.038, abs(band_t - 0.5));
        border = clamp(outer_rim + inner_rim, 0.0, 1.0);

        // Counter-rotating carved rune frieze inside the hollow ring
        float rot_a = ang + t * u_spin_speed * 0.7;
        float cell_n = 20.0;
        float ua = (rot_a + 3.14159265) / 6.2831853 * cell_n;
        if (band_t > 0.16 && band_t < 0.84) {
            vec2 r_uv = vec2(fract(ua), (band_t - 0.16) / 0.68);
            runes = ancient_rune_glyph(r_uv, floor(ua) + 7.0);
        }

        // Radial notched ticks around the danger annulus
        float tick_a = mod(ang - t * u_spin_speed * 0.35 + 0.1309, 0.2618) - 0.1309;
        float ticks = 1.0 - smoothstep(0.008, 0.022, abs(tick_a) * dist);
        geometry = clamp(mid_ring * 0.55 + ticks * 0.45, 0.0, 1.0);

        float wave_r = mix(u_inner_ratio, 1.0, u_progress);
        charged = 1.0 - smoothstep(wave_r - 0.025, wave_r + 0.015, dist);
        wave_front = 1.0 - smoothstep(0.0, 0.042, abs(dist - wave_r));
    } else {
        // === CARVED ANCIENT RUNIC CIRCLE ===
        if (dist > 1.0) discard;
        mask = 1.0;

        float outer_rim = 1.0 - smoothstep(0.018, 0.042, 1.0 - dist);
        float band_rim = 1.0 - smoothstep(0.008, 0.022, abs(dist - 0.80));
        float inner_rim = 1.0 - smoothstep(0.008, 0.022, abs(dist - 0.46));
        float core_rim = 1.0 - smoothstep(0.008, 0.022, abs(dist - 0.18));
        border = clamp(outer_rim + band_rim * 0.75, 0.0, 1.0);

        // Outer carved ancient rune frieze (r = 0.81..0.96), slowly rotating
        if (dist > 0.81 && dist < 0.96) {
            float rot_a = ang + t * u_spin_speed;
            float cell_n = 20.0;
            float ua = (rot_a + 3.14159265) / 6.2831853 * cell_n;
            vec2 r_uv = vec2(fract(ua), (dist - 0.81) / 0.15);
            runes = ancient_rune_glyph(r_uv, floor(ua));
        }

        // Inner counter-rotating sacred twin-triangle hexagram & compass ticks!
        float tri_a = star_geometry(p, 0.39, 3.0, -t * u_spin_speed * 0.85);
        float tri_b = star_geometry(p, 0.39, 3.0, -t * u_spin_speed * 0.85 + 1.0471975);
        float hex_ring = (tri_a + tri_b) * step(dist, 0.80);

        // 12 radial compass notches between inner & outer rings
        float notch_a = mod(ang + t * u_spin_speed * 0.25 + 0.2618, 0.5236) - 0.2618;
        float notches = (1.0 - smoothstep(0.007, 0.018, abs(notch_a) * dist)) * step(0.46, dist) * step(dist, 0.80);

        geometry = clamp(inner_rim * 0.78 + core_rim * 0.85 + hex_ring * 0.72 + notches * 0.55, 0.0, 1.0);

        charged = 1.0 - smoothstep(u_progress - 0.025, u_progress + 0.015, dist);
        wave_front = 1.0 - smoothstep(0.0, 0.045, abs(dist - u_progress));
    }

    // Imminent detonation pulse when charge approaches 100%
    float imminent = smoothstep(0.76, 1.0, u_progress) * (0.5 + 0.5 * sin(t * 28.0));
    float pattern = clamp(border + runes * 1.15 + geometry * 0.82, 0.0, 1.0);

    // Subtle dark carved ground-etching bed so ancient runes stay razor-sharp on grass, snow, or sand!
    vec3 dark_etch = u_color.rgb * 0.16;
    vec3 base_fill = mix(u_color.rgb * 0.75, u_color.rgb * 1.25, charged);
    vec3 rune_glow = mix(u_color.rgb * 1.45, u_accent_color.rgb * 1.65, clamp(charged * 0.65 + wave_front * 0.85 + imminent * 0.55 + u_is_player_spell * 0.35, 0.0, 1.0));

    vec3 col = mix(dark_etch, base_fill, 0.58 + charged * 0.35);
    col = mix(col, rune_glow, clamp(pattern + wave_front * 0.9, 0.0, 1.0));
    col += u_accent_color.rgb * (wave_front * 0.75 + imminent * 0.38);

    // Clean alpha hierarchy: translucent danger zone + crisp opaque runes & outer rim
    float base_alpha = mix(0.16, 0.44, charged) + imminent * 0.14;
    float line_alpha = clamp(border * 0.94 + runes * 0.92 + geometry * 0.72 + wave_front * 0.95, 0.0, 0.98);
    float final_alpha = clamp(max(base_alpha, line_alpha) * mask, 0.0, 0.98);

    ALBEDO = col;
    ALPHA = final_alpha;
}
