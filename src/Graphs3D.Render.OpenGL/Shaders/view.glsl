layout(std430,binding=0) readonly buffer Nodes { vec4 points[]; };
uniform vec3 eye, rightAxis, upAxis, forwardAxis;
uniform vec2 size;
uniform float focal, distanceScale, samples, density, crowding;
uniform float cursor;
uniform int pathLength, closeView;
const float nearPlane = 0.055;
const vec2 corners[6] = vec2[](vec2(-1,-1),vec2(1,-1),vec2(-1,1),vec2(-1,1),vec2(1,-1),vec2(1,1));

vec3 camera(vec3 world) {
    vec3 d = world - eye;
    return vec3(dot(d,rightAxis), dot(d,upAxis), dot(d,forwardAxis));
}

vec4 clipPosition(vec3 p) {
    return vec4(p.xy * (2.0*focal/size), p.z - 2.0*nearPlane, p.z);
}

float visibility(float z) {
    float depth = z / distanceScale;
    if (closeView != 0) return smoothstep(0.32,0.78,depth)*exp(-max(0.0,depth-0.86)*(1.48+2.9*crowding));
    return clamp(exp(-1.9*(depth-0.75)),0.13,1.0);
}

float scale() { return size.y / 1080.0; }
vec3 routeColor(float index) {
    return index <= cursor ? vec3(1.0,0.83,0.47) : vec3(1.0,0.51,0.12);
}
vec3 sky(vec2 uv) {
    vec2 d=(uv-vec2(0.52,0.54))*vec2(1.32,1);
    return vec3(0.012,0.027,0.060) + vec3(0.041,0.097,0.132)*exp(-4.5*dot(d,d));
}
