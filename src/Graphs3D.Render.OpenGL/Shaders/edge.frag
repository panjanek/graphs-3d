#version 450 core
#include view.glsl
flat in vec2 a, b;
flat in int kind;
flat in float linkAlpha;
in float rank;
out vec4 color;
void main() {
    vec2 px=gl_FragCoord.xy/samples-size*0.5;
    vec2 d=b-a;
    float t=clamp(dot(px-a,d)/max(dot(d,d),0.0001),0,1);
    float dist=length(px-mix(a,b,t));
    float z=1.0/gl_FragCoord.w;
    float zoom = clamp(distanceScale/z,0.25,2.4);
    float fog = visibility(z);
    if (kind==1) {
        float width=clamp(zoom,0.68,1.9)*(closeView!=0 ? 3.35 : mix(2.4,1.45,density))*scale();
        if (alternativeLength>0) width*=.82;
        float core=1.0-smoothstep(width-0.56/samples,width+0.56/samples,dist);
        float halo=0.36*glowAmount*exp(-dist/max(0.1,2.45*width));
        vec3 glow=routeColor(rank);
        float fade=closeView!=0 ? clamp(fog*2.7,0.0,1.0) : 1;
        color=vec4(flatStyle!=0 ? glow : mix(glow,vec3(1,.93,.70),0.45*exp(-dist/width)),max(core,halo)*fade*linkAlpha);
    } else {
        vec3 ink=kind==-2 ? deadColor : (kind==-1 ? reachableColor : unknownColor);
        if (flatStyle==0) ink=mix(ink,vec3(.55,.65,.82),.25);
        float w=linkWidth(zoom);
        float cover=clamp((w-dist)*samples+0.5,0,1);
        float opacity=(closeView!=0 ? .33*exp(-1.12*crowding) : mix(0.74,0.27,density)*exp(-1.85*crowding))*fog;
        if (kind==-1) opacity*=1.32;
        if (flatStyle!=0) opacity*=kind==-2 ? 1.65 : 1.25;
        color=vec4(ink,cover*opacity*(kind==-2 ? deadEdgeOpacity : edgeOpacity)*linkAlpha);
    }
}
