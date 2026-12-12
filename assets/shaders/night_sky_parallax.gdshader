shader_type canvas_item;

uniform sampler2D layer_texture : filter_nearest, repeat_enable;
uniform vec2 scroll_offset = vec2(0.0, 0.0);
uniform vec2 viewport_size = vec2(600.0, 300.0);
uniform float vertical_margin = 0.06;
uniform bool tile_horizontal = true;
uniform float twinkle_strength = 0.0;
uniform float twinkle_speed = 2.4;

void fragment() {
	vec2 tex_size = vec2(textureSize(layer_texture, 0));
	float vp_aspect = viewport_size.x / max(viewport_size.y, 1.0);
	float tex_aspect = tex_size.x / max(tex_size.y, 1.0);
	float aspect_scale = vp_aspect / max(tex_aspect, 0.001);

	vec2 uv;
	float v_scale = 1.0 - vertical_margin * 2.0;
	uv.y = clamp(UV.y * v_scale + vertical_margin + scroll_offset.y, 0.001, 0.999);

	// Match horizontal scale with v_scale so pixels stay strictly 1:1 (perfectly round moon)
	float raw_x = (UV.x - 0.5) * (aspect_scale * v_scale) + 0.5 + scroll_offset.x;
	if (tile_horizontal) {
		uv.x = fract(raw_x);
	} else {
		uv.x = clamp(raw_x, 0.001, 0.999);
	}

	vec4 col = texture(layer_texture, uv);

	if (twinkle_strength > 0.0 && col.a > 0.01) {
		vec2 cell = floor(uv * tex_size * 0.5);
		float phase = fract(sin(dot(cell, vec2(127.1, 311.7))) * 43758.5453) * 6.283185;
		float wave = 0.5 + 0.5 * sin(TIME * twinkle_speed + phase);
		col.a *= mix(1.0 - twinkle_strength, 1.0, wave);
	}

	COLOR = col;
}
