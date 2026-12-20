#version 450 core
#include view.glsl
#include instances.glsl
flat out vec2 a, b;
flat out int kind;
flat out float linkAlpha;
out float rank;
uniform int highlight;
uniform int live;
uniform float crossLinkOpacity;
void main() {
    ivec2 pair = alternativeLength>0 ? ivec2(gl_InstanceID, gl_InstanceID+1)
        : highlight==1 ? ivec2(route[gl_InstanceID], route[gl_InstanceID+1]) : linkAt(instanceId(true));
    // Undirected context links use descending endpoint order to flag a cross-link.
    bool extra=highlight==0 && crossLinkOpacity<1.0 && pair.x>pair.y;
    linkAlpha=extra ? crossLinkOpacity : 1.0;
    if (extra) pair=pair.yx;
    float first=growth(pair.x), second=growth(pair.y);
    if (min(first,second)<=0.001) { gl_Position=vec4(0,0,2,1); return; }
    vec4 from = points[pair.x], to = points[pair.y];
    kind = (from.w==-2 || to.w==-2) ? -2 : (from.w!=0 && to.w!=0 ? -1 : 0);
    if (alternativeLength>0 || (pathLength>0 && min(from.w,to.w)>0 && abs(from.w-to.w)==1)) kind=1;
    if ((kind==1) != (highlight==1)) { gl_Position=vec4(0,0,2,1); return; }
    // Grow from the older endpoint, even if the cached link is sorted by ID.
    if (live!=0) {
        // Moving endpoints already grow out of the parent. Keep links attached.
        linkAlpha*=min(first,second);
    } else if (growing!=0) {
        if (birth(pair.x)<=birth(pair.y)) to=mix(from,to,second);
        else from=mix(to,from,first);
    }
    vec3 p = camera(from.xyz), q = camera(to.xyz);
    if (max(p.z,q.z) <= nearPlane) { gl_Position=vec4(0,0,2,1); return; }
    if (p.z < nearPlane) {
        float u=(nearPlane-p.z)/(q.z-p.z);
        p=mix(p,q,u);
        from.w=mix(from.w,to.w,u);
    }
    if (q.z < nearPlane) {
        float u=(nearPlane-q.z)/(p.z-q.z);
        q=mix(q,p,u);
        to.w=mix(to.w,from.w,u);
    }

    a = p.xy*focal/p.z;
    b = q.xy*focal/q.z;
    vec2 delta=b-a;
    vec2 tangent=delta/max(0.00001,length(delta));
    vec2 normal=vec2(-tangent.y,tangent.x);
    vec2 corner=corners[gl_VertexID];
    vec3 endPoint=corner.x<0 ? p : q;
    // Perspective-correct interpolation keeps the trail boundary under the marker.
    rank = corner.x<0 ? from.w : to.w;
    // Cover the widest point on the strip and its antialiased edge.
    float zoom=clamp(distanceScale/min(p.z,q.z),0.25,2.4);
    float margin=kind==1 ? 17.0*scale()+1 : linkWidth(zoom)+0.6/samples;
    // Keep endpoint depths at their exact screen coordinates.
    vec2 offset = normal * corner.y * margin;
    gl_Position=clipPosition(endPoint);
    gl_Position.xy+=offset*2.0/size*gl_Position.w;
}
