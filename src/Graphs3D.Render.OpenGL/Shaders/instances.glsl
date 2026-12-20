layout(std430,binding=3) readonly buffer Path { int route[]; };
layout(std430,binding=6) readonly buffer Commands { uvec4 draw[]; };
layout(std430,binding=7) readonly buffer Visible { int visible[]; };
uniform int culling;

int instanceId(bool edge) {
    if (culling==0) return gl_InstanceID;
    if (draw[edge ? 1 : 0].y==uint(edge ? linkCount : nodeCount)) return gl_InstanceID;
    return visible[(edge ? nodeCount/4 : 0)+gl_InstanceID];
}
