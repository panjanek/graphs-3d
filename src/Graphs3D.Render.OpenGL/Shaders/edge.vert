#version 450 core
#include view.glsl
layout(std430,binding=1) readonly buffer Edges { ivec2 links[]; };
flat out vec2 a, b;
flat out int kind;
flat out float rank;
uniform int highlight;
void main() {
    ivec2 pair = links[gl_InstanceID];
    vec4 from = points[pair.x], to = points[pair.y];
    vec3 p = camera(from.xyz), q = camera(to.xyz);
    if (max(p.z,q.z) <= nearPlane) { gl_Position=vec4(0,0,2,1); return; }
    if (p.z < nearPlane) p=mix(p,q,(nearPlane-p.z)/(q.z-p.z));
    if (q.z < nearPlane) q=mix(q,p,(nearPlane-q.z)/(p.z-q.z));

    a = p.xy*focal/p.z;
    b = q.xy*focal/q.z;
    vec2 delta=b-a;
    vec2 tangent=delta/max(0.00001,length(delta));
    vec2 normal=vec2(-tangent.y,tangent.x);
    vec2 corner=corners[gl_VertexID];
    vec3 endPoint=corner.x<0 ? p : q;
    kind = (from.w==-2 || to.w==-2) ? -2 : (from.w!=0 && to.w!=0 ? -1 : 0);
    rank = max(from.w,to.w);
    if (pathLength>0 && min(from.w,to.w)>0 && abs(from.w-to.w)==1) kind=1;
    if ((kind==1) != (highlight==1)) { gl_Position=vec4(0,0,2,1); return; }
    float margin = (kind==1 ? 17.0 : 4.0)*scale() + 1;
    // Keep endpoint depths at their exact screen coordinates.
    vec2 offset = normal * corner.y * margin;
    gl_Position=clipPosition(endPoint);
    gl_Position.xy+=offset*2.0/size*gl_Position.w;
}
