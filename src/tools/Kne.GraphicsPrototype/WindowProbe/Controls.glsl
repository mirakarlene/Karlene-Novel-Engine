#ifdef KNE_CONTROLS
    if (p.style.z == 3 || p.style.z == 4) {
        vec2 logical = (uv * p.viewport - p.stroke.xy) / p.stroke.zw;
        if (any(lessThan(logical,vec2(0))) || any(greaterThanEqual(logical,vec2(1)))) {
            result = vec4(0,0,0,1);
            return;
        }
        vec4 color;
        if (p.style.z == 3) color = invertScene(logical);
        else if (p.fill.y == p.stroke.w) color = movingScene(logical);
        else {
            // Recorded WPF renders the filter at monitor DPI before
            // projecting to 96 DPI. Interpolate the two physical rows.
            float row = logical.y * p.fill.y - 0.5;
            vec2 lower = vec2(logical.x,(floor(row)+0.5)/p.fill.y);
            color = mix(movingScene(lower),movingScene(lower+vec2(0,1.0/p.fill.y)),fract(row));
        }
        if (p.style.w > 1) {
            vec3 c = color.rgb;
            color.rgb = mix(pow((c + 0.055) / 1.055, vec3(2.4)), c / 12.92, lessThanEqual(c, vec3(0.04045))) * p.style.w;
        }
        result = color;
        return;
    }
#endif
