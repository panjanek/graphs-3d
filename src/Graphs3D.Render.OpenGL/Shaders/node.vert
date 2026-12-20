#version 450 core
#include view.glsl
flat out vec3 center;
flat out float radius;
flat out int tag;
uniform int highlight;
uniform int markerId;
void main() {
    vec4 node = points[highlight==3 ? markerId : gl_InstanceID];
    center = camera(node.xyz);
    tag = int(node.w);
    if (pathLength==0 && tag>0) tag=-1;
    if ((tag>0) != (highlight>0) || (highlight!=3 && tag==current)) {
        gl_Position=vec4(0,0,2,1); return;
    }
    if (center.z <= nearPlane || (closeView!=0 && visibility(center.z)<0.004)) {
        gl_Position=vec4(0,0,2,1); return;
    }
    float minPixels = tag==current ? 10.0 : (tag>0 ? 4.1 : 1.15-0.37*crowding);
    float r=tag==current ? 0.145 : (tag>0 ? 0.107 : 0.072);
    float px=clamp(r*focal/center.z,minPixels*scale(),(tag>0 ? 33 : 26)*scale());
    if (closeView!=0) {
        // Shrink near occluders out of view instead of leaving dark silhouettes.
        px*=smoothstep(0.32,0.73,center.z/distanceScale);
        if (tag<=0) px*=1.0-0.28*crowding;
    }
    radius=px*center.z/focal;
    float extent=px*(highlight>=2 ? 5.2 : 1.65)+1;
    gl_Position=clipPosition(center);
    gl_Position.xy+=corners[gl_VertexID]*extent*2.0/size*gl_Position.w;
}
