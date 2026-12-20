layout(std430,binding=0) readonly buffer Nodes { vec4 points[]; };
layout(std430,binding=1) readonly buffer Edges { uint packedLinks[]; };
layout(std430,binding=2) readonly buffer BirthTimes { float births[]; };
uniform int nodeCount, linkCount;
ivec2 linkAt(int id) {
    uint lo=packedLinks[id];
    uvec2 ids=uvec2(lo&65535u,lo>>16);
    if (nodeCount>65536) {
        uint high=packedLinks[linkCount+id/4] >> ((id%4)*8);
        ids|=uvec2(high&15u,(high>>4)&15u)<<16;
    }
    return ivec2(ids);
}
uniform int growing;
uniform int alternativeLength;
uniform vec3 alternativeColor;
uniform float frameTime, fadeSeconds;
uniform vec3 backgroundColor, hazeColor, reachableColor, deadColor, unknownColor, completedColor, aheadColor;
uniform float edgeOpacity, glowAmount, nodeScale;
uniform float nodeOpacity, deadOpacity, deadEdgeOpacity;
uniform int flatStyle;

// Alternative overlays store their own XYZ and birth time in a short buffer.
float birth(int id) { return alternativeLength>0 ? points[id].w : births[id]; }
float growth(int id) {
    if (growing==0) return 1.0;
    float age=frameTime-birth(id);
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
float linkWidth(float zoom) {
    return max(scale()*zoom*(closeView!=0 ? .9 : mix(1.15,0.54,density)),0.32/samples);
}
vec3 routeColor(float index) {
    if (alternativeLength>0) return alternativeColor;
    return index <= cursor ? completedColor : aheadColor;
}
vec3 sky(vec2 uv) {
    vec2 d=(uv-vec2(0.52,0.54))*vec2(1.32,1);
    return mix(backgroundColor,hazeColor,exp(-4.5*dot(d,d)));
}
