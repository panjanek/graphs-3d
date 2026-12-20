#version 450 core
#include view.glsl
out vec4 color;
void main() {
    vec2 uv=gl_FragCoord.xy / (size*samples);
    float grain = fract(52.982 * fract(dot(gl_FragCoord.xy, vec2(0.06711,0.00584)))) - 0.5;
    color=vec4(sky(uv)+grain*0.008,1);
}
