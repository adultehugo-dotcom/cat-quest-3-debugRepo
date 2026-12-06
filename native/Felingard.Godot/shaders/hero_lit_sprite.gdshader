shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_disabled;

uniform sampler2D u_albedo_tex : source_color, filter_linear_mipmap;
uniform vec4 u_tint : source_color = vec4(1.0, 1.0, 1.0, 1.0);
uniform float u_hit_flash : hint_range(0.0, 1.0) = 0.0;
uniform bool u_flip_h = false;

void fragment() {
	vec2 uv = UV;
	if (u_flip_h) {
		uv.x = 1.0 - uv.x;
	}
	vec4 tex = texture(u_albedo_tex, uv);
	vec3 col = mix(tex.rgb * u_tint.rgb, vec3(1.0, 0.95, 0.9), u_hit_flash);
	ALBEDO = col;
	ALPHA = tex.a * u_tint.a;
	ALPHA_SCISSOR_THRESHOLD = 0.35;
	ROUGHNESS = 0.65;
	EMISSION = vec3(1.0, 0.9, 0.85) * (u_hit_flash * 0.9);
}
