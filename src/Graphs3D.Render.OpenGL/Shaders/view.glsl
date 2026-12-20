layout(std430,binding=0) readonly buffer Nodes { vec4 points[]; };
layout(std430,binding=2) readonly buffer BirthTimes { float births[]; };
uniform int growing;
uniform float frameTime, fadeSeconds;
uniform vec3 backgroundColor, hazeColor, reachableColor, deadColor, unknownColor, completedColor, aheadColor;
uniform float edgeOpacity, glowAmount, nodeScale;

float growth(int id) {
    if (growing==0) return 1.0;
    float age=frameTime-births[id];
    return fadeSeconds==0.0 ? step(0.0,age) : smoothstep(0.0,fadeSeconds,age);
}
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
    return index <= cursor ? completedColor : aheadColor;
}
vec3 sky(vec2 uv) {
    vec2 d=(uv-vec2(0.52,0.54))*vec2(1.32,1);
    return mix(backgroundColor,hazeColor,exp(-4.5*dot(d,d)));
}
