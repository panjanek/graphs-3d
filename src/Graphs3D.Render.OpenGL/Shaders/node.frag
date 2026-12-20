#version 450 core
#include view.glsl
flat in vec3 center;
flat in float radius;
flat in int tag;
flat in float haloOpacity;
uniform int highlight;
out vec4 color;
void main() {
    vec2 px=gl_FragCoord.xy/samples-size*0.5;
    vec3 ray=normalize(vec3(px,focal));
    float travel=dot(ray,center);
    vec3 perpendicular=ray*travel-center;
    float h=radius*radius-dot(perpendicular,perpendicular);
    bool marker = highlight==3;
    vec3 ink=tag>0 ? routeColor(float(tag)) : (tag==-1 ? reachableColor :
             (tag==-2 ? deadColor : unknownColor));
    float fade=visibility(center.z);
    if(tag>0) fade=closeView!=0 ? clamp(visibility(center.z)*1.6,0.0,1.0) : 1;
    if(marker) {
        ink=vec3(.98,1,1);
        fade=1;
    }
    if(h<0.0) {
        if(highlight<2) discard;
        vec2 delta=abs(px-center.xy*focal/center.z);
        float d=length(delta);
        float r=radius*focal/center.z;
        float halo=exp(-d/r)*(marker ? 1.12 : .74)*glowAmount;
        float ring=0;
        if(alternativeLength>0) {
            if(tag==1 || tag==alternativeLength)
                ring=1.0-smoothstep(1.0*scale(),2.0*scale(),abs(d-2.05*r));
        } else if(marker || tag==1 || tag==pathLength) {
            float edge = tag==pathLength && !marker ? delta.x+delta.y-2.25*r : d-1.58*r;
            ring=1.0-smoothstep(0.9*scale(),1.85*scale(),abs(edge));
        }
        if (alternativeLength==0 && tag==pathLength && !marker && flatStyle==0) ink=vec3(.25,1,.88);
        gl_FragDepth=gl_FragCoord.z;
        color=vec4(ink, max(ring,halo)*fade*haloOpacity);
        return;
    }
    if (highlight==2) discard;
    float hit=travel-sqrt(h);
    vec3 n=normalize(ray*hit-center);
    vec3 light=normalize(vec3(-.43,.68,-.68));
    float diffuse=max(0.0,dot(n,light));
    float fresnel=pow(1.0-max(0.0,dot(n,-ray)),3);
    vec3 reflection=reflect(ray,n);
    float specular=pow(max(0.0,dot(reflection,light)),22);
    float edgeLight=pow(max(0.0,dot(n,normalize(vec3(.58,-.8,.22)))),4);
    vec3 lit=ink*(0.23+.82*diffuse+0.46*edgeLight+0.35*fresnel)
             + vec3(.77,.90,1)*(.78*specular+.19*fresnel);
    if (tag>0) lit+=0.19*ink;
    if (flatStyle!=0) {
        // Keep saturation through the shadow, with just enough relief to read depth.
        lit=ink*(0.68+0.38*diffuse+0.1*fresnel);
        if (tag>0) lit=ink*(0.86+0.2*diffuse);
    }
    if (marker) lit=mix(lit,vec3(.93,.99,1),.68);
    gl_FragDepth=1.0-nearPlane/(ray.z*hit);
    if (tag<=0 && flatStyle==0) lit=mix(sky(px/size+.5),lit,exp(-0.49*crowding));
    if (tag<=0 && (nodeOpacity<1 || deadOpacity<1)) {
        color=vec4(lit,fade*(tag==-2 ? deadOpacity : nodeOpacity));
        return;
    }
    if (closeView!=0 && (tag>0 || center.z<distanceScale*.78)) {
        color=vec4(lit,fade);
    } else {
        color=vec4(mix(sky(px/size+.5),lit,fade),1);
    }
}
