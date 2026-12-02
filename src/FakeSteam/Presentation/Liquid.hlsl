sampler2D input : register(s0);
sampler2D protection : register(s1);
float progress : register(c0);
float strength : register(c1);
float2 center : register(c2);
float2 size : register(c3);
float disc : register(c4);
float4 cartridgeBounds : register(c5);
float4 selectionBounds : register(c6);
float discOutlineRadius : register(c7);
float multiplier : register(c8);
float4 main(float2 uv : TEXCOORD) : COLOR
{
    float amplitude = strength * multiplier;
    float2 delta = (uv - center) / size;
    float radius = length(delta);
    // An impact moves a narrow wavefront outwards, followed by two weaker wakes.
    float ring = radius - (0.65 + progress * 2.4);
    float lead = sin(ring * 17) * exp(-ring * ring * 18);
    float wake1 = ring + .30;
    float wake2 = ring + .58;
    float ripple = (lead + .46 * sin(wake1 * 17) * exp(-wake1 * wake1 * 22)
        + .20 * sin(wake2 * 17) * exp(-wake2 * wake2 * 26)) * amplitude;
    float outside = smoothstep(.995, 1.015, radius);
    float envelope = outside * exp(-max(0, radius - 1.015) * 5.2);
    // Several spiral arms travel in the same direction as the disc.
    float polar = atan2(delta.y, delta.x);
    float phase = progress * .017453293;
    float spiral = polar * 4 + log(max(radius,.1)) * 7 - phase;
    float broad = sin(spiral);
    float detail = sin(spiral * 2 + radius * 3 + .65);
    float flow = broad * .55 + detail * .14;
    float vortex = envelope * amplitude;
    // Keep the direction consistently rotational, with a gentle travelling variation.
    // Inverse texture lookup: negative sampling rotation produces clockwise visible flow,
    // matching the disc while the wake strength rises from zero.
    float angle = -vortex * (.317 + flow * .245);
    float2 rotated = float2(delta.x * cos(angle) - delta.y * sin(angle),
                           delta.x * sin(angle) + delta.y * cos(angle));
    float2 outward = delta / max(radius,.01);
    float surfaceSlope = (cos(spiral) * .023 + cos(spiral * 2 + radius * 3 + .65) * .008) * vortex;
    float2 offset = lerp(outward * ripple * .24,
        rotated - delta + outward * surfaceSlope, disc) * size;
    // Protect the artwork and selector; the surrounding scene still refracts.
    float cartridge = step(.001,tex2D(protection,uv).a);
    float selected = step(selectionBounds.x,uv.x)*step(uv.x,selectionBounds.z)
        *step(selectionBounds.y,uv.y)*step(uv.y,selectionBounds.w);
    float protectedImage = max(selected,lerp(cartridge,step(radius,discOutlineRadius),disc));
    offset *= 1 - protectedImage;
    float2 sampleUV = uv + offset;
    // Do not pull cartridge or disc artwork into the surrounding scene.
    float samplesCartridge = step(.001,tex2D(protection,sampleUV).a);
    float samplesDisc = step(length((sampleUV - center) / size), discOutlineRadius);
    float samplesSelection = step(selectionBounds.x,sampleUV.x)*step(sampleUV.x,selectionBounds.z)
        *step(selectionBounds.y,sampleUV.y)*step(sampleUV.y,selectionBounds.w);
    sampleUV=lerp(sampleUV,uv,max(samplesSelection,lerp(samplesCartridge,samplesDisc,disc)));
    float valid = step(0, sampleUV.x) * step(sampleUV.x, 1) * step(0, sampleUV.y) * step(sampleUV.y, 1);
    float4 color = tex2D(input, saturate(sampleUV)) * valid;
    // Shade the wave's actual slope using the same upper-left key as the meshes.
    float dWave = ((17*cos(ring*17)-36*ring*sin(ring*17))*exp(-ring*ring*18)
        + .46*(17*cos(wake1*17)-44*wake1*sin(wake1*17))*exp(-wake1*wake1*22)
        + .20*(17*cos(wake2*17)-52*wake2*sin(wake2*17))*exp(-wake2*wake2*26))*amplitude;
    float2 tangent=float2(-outward.y,outward.x);
    float radialSlope=(cos(spiral)*7/max(radius,.1)+.14*cos(spiral*2+radius*3+.65)*(14/max(radius,.1)+3));
    float angularSlope=(cos(spiral)*4+.28*cos(spiral*2+radius*3+.65)*4)/max(radius,.1);
    float2 slope=lerp(outward*dWave*.03,(outward*radialSlope+tangent*angularSlope)*vortex*.024,disc);
    float3 normal=normalize(float3(-slope.x,slope.y,1));
    float3 light=normalize(float3(-.65,.9,1.7));
    float3 halfway=normalize(light+float3(0,0,1));
    float diffuse=dot(normal,light)-light.z;
    float shine=pow(saturate(dot(normal,halfway)),48)-pow(halfway.z,48);
    float fresnel=.04+.96*pow(1-saturate(dot(normal,float3(0,.8,.6))),5);
    float waterLight=clamp(diffuse*.18+shine*(.16+fresnel*.24),-.15,.23);
    color.rgb=color.rgb*(1+waterLight)+max(0,waterLight)*.10*color.a;
    // Broad moving glints describe the curved water surface without drawing rings.
    float glint = pow(saturate(.5 + .5 * cos(spiral + .7 * detail)), 10) * vortex * disc;
    float trough = pow(saturate(.5 - .5 * cos(spiral + .7 * detail)), 3) * vortex * disc;
    color.rgb = color.rgb * (1 - .06 * trough) + glint * .075 * color.a;
    color = lerp(color, tex2D(input, uv), protectedImage);
    return color;
}
