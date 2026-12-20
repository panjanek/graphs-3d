#version 450 core
#include view.glsl
#include instances.glsl
flat out vec3 center;
flat out float radius;
flat out int tag;
uniform int highlight;
uniform vec3 markerPosition;
uniform int markerVisible;
flat out float haloOpacity;
void main() {
    bool marker = highlight==3;
    int id=alternativeLength>0 ? gl_InstanceID : marker ? 0 : (highlight>0 ? route[gl_InstanceID] : instanceId(false));
    float amount = marker ? 1.0 : growth(id);
    if (amount<=0.001) { gl_Position=vec4(0,0,2,1); return; }
    vec4 node = marker ? vec4(markerPosition,1) : points[id];
    haloOpacity = highlight==2 && markerVisible!=0 ? smoothstep(0.0,0.35,distance(node.xyz,markerPosition)) : 1.0;
    center = camera(node.xyz);
    tag = alternativeLength>0 ? id+1 : int(node.w);
    if (pathLength==0 && tag>0) tag=-1;
    if ((tag>0) != (highlight>0)) {
        gl_Position=vec4(0,0,2,1); return;
    }
    if (center.z <= nearPlane || (closeView!=0 && visibility(center.z)<0.004)) {
        gl_Position=vec4(0,0,2,1); return;
    }
    float minPixels = marker ? 10.0 : (tag>0 ? 4.1 : 1.15-0.37*crowding);
    float r=marker ? 0.145 : (tag>0 ? 0.107 : 0.072);
    float px=clamp(r*focal/center.z,minPixels*scale(),(tag>0 ? 33 : 26)*scale());
    if (!marker) px*=amount*nodeScale;
    if (alternativeLength>0 && tag!=1 && tag!=alternativeLength) px*=.86;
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
