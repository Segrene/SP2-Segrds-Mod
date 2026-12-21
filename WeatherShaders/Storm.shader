Shader "Hidden/WutheringWinds/SP2Volume"
{
    Properties { _Noise ("Density", 3D) = "white" {} }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #include "UnityCG.cginc"
        struct ScreenVertex { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        ScreenVertex fullscreen(uint id : SV_VertexID)
        {
            ScreenVertex o;
            float2 xy = float2((id << 1) & 2, id & 2);
            o.pos = float4(xy * 2 - 1, 0, 1);
            o.uv = xy;
            #if UNITY_UV_STARTS_AT_TOP
                o.uv.y = 1 - o.uv.y;
            #endif
            return o;
        }
        Texture2D<float> _WWDepth;
        SamplerState sampler_WWDepth;
        float distanceZ(float2 uv)
        {
            return LinearEyeDepth(_WWDepth.SampleLevel(sampler_WWDepth, uv, 0));
        }
        ENDHLSL

        Pass
        {
            Name "VOLUME"
            HLSLPROGRAM
            #pragma vertex fullscreen
            #pragma fragment march
            #pragma target 4.5
            sampler3D _Noise;
            float4 _RayX, _RayY, _RayZ, _Sun, _Light, _Shade;
            float4 _Deck, _Travel;
            float4 _Cells[103], _Shape[103], _Flashes[103];
            float4 _Banks, _BankEye, _SeaFog;
            float _Haze;
            float _Veil;
            float _Darkness;
            int _Count, _Steps;
            float _Far;

            float baseNoise(float3 p)
            {
                return tex3Dlod(_Noise, float4(p,0)).r;
            }

            // A periodic, prefiltered field forms large billows. Displace and erode
            // its perimeter at two smaller scales, preserving a dense interior.
            float detail(float3 p)
            {
                float large = baseNoise(p);
                float medium = baseNoise(p.zxy * 3.27 + large * 0.18);
                float fine = baseNoise(p.yzx * 10.3 + medium * 0.24);
                return large * 0.51 + medium * 0.31 + fine * 0.18;
            }

            void scatter(inout float4 result, float optical, float height, float occlusion,
                         float sunPhase, float glow, float distanceM)
            {
                float alpha = 1 - exp2(-optical);
                float direct = exp2(-max(0,occlusion) * 4.0);
                float3 light = lerp(_Shade.rgb, _Light.rgb, 0.25 * height + 0.68 * direct);
                light += _Light.rgb * (direct * (0.13 + sunPhase)) + glow * float3(0.67,0.8,1);
                float haze = 1 - exp2(-distanceM * 0.000032);
                light = lerp(light, _Light.rgb * float3(0.68,0.8,0.93), haze * 0.52);
                result += (1 - result.a) * alpha * float4(light,1);
            }

            void deck(inout float4 result, float3 dir, float limit, float phase, float jitter)
            {
                if (_Deck.z < 0.002 || result.a > 0.985) return;
                // Slab boundaries are camera relative, in metres.
                float dy = abs(dir.y) < 0.0001 ? 0.0001 : dir.y;
                float2 hit = _Deck.xy / dy;
                float start = max(0, min(hit.x,hit.y));
                float end = min(limit, max(hit.x,hit.y));
                if (end <= start) return;
                float thickness = _Deck.y - _Deck.x;
                float stepM = min((end - start) / _Steps, max(180, thickness * 0.13));
                // Fade long grazing paths into the horizon instead of cutting the
                // slab off at the far clip plane (which changes with ViewDistance).
                float nearFade = min(_Far * 0.28, 32000);
                float farFade = min(_Far * 0.93, 95000);
                float coverage = 1 - smoothstep(nearFade, farFade, start);
                float4 layer = 0;
                float3 sun = _Sun.xyz;
                [loop] for (int k = 0; k < _Steps; k++)
                {
                    float t = start + (k + jitter) * stepM;
                    if (t >= end || layer.a > 0.987 || coverage <= 0) break;
                    float3 p = dir * t;
                    float h = saturate((p.y - _Deck.x) / thickness);
                    float3 uv = (p + _Travel.xyz) * float3(0.000167,0.00024,0.000167);
                    float banks = baseNoise(uv.zxy * 0.36 + 0.26);
                    uv.xz += float2(0.31,-0.23) * banks;
                    uv.y += 0.13 * baseNoise(uv.xzy * 0.19);
                    float envelope = min(h * 3.8, (1 - h) * 2.1);
                    float amount = envelope + (detail(uv) - 0.50) * 2.25 + (banks - 0.5) * 0.87;
                    float threshold = lerp(0.95,0.52,saturate(_Deck.z * 0.74));
                    float d = saturate((amount - threshold) * 4.0);
                    d *= saturate(min(h,1-h) * 20);
                    if (d < 0.005) continue;
                    float3 toward = uv + sun * 0.032;
                    float shade = (baseNoise(toward) * 0.56 + baseNoise(toward.zxy * 3.27 + 0.09) * 0.44 - 0.50);
                    float shadow = saturate((1 - h) * 0.98 + shade * 1.42 - 0.25
                        + (banks - 0.5) * 0.57 - (1 - d) * 0.18);
                    scatter(layer, d * stepM * _Deck.z * 13.0 / thickness, h, shadow, phase, _Deck.w, t);
                }
                result += (1 - result.a) * layer * coverage;
            }

            void cells(inout float4 result, float3 dir, float startM, float cellLimit, float phase, float jitter)
            {
                // Cull each ellipsoid analytically before any 3D texture reads.
                [loop] for (int j = 0; j < _Count; j++)
                {
                    if (result.a > 0.985) break;
                    float4 cell = _Cells[j], shape = _Shape[j];
                    float3 invR = float3(cell.w, shape.x, cell.w);
                    float3 o = -cell.xyz * invR;
                    float3 v = dir * invR;
                    float a = dot(v,v), b = dot(o,v);
                    float det = b*b - a * (dot(o,o) - 1.33);
                    if (det <= 0) continue;
                    float halfChord = sqrt(det);
                    float begin = max(startM, (-b - halfChord) / a);
                    float end = min(cellLimit, (-b + halfChord) / a);
                    if (end <= begin) continue;
                    float glow = 0;
                    if (shape.w > 0.001)
                    {
                        // Scattering peaks along the current bolt direction, with a soft halo.
                        float3 toBolt = cell.xyz + _Flashes[j].xyz;
                        float aim = saturate(dot(dir,toBolt) * rsqrt(max(1,dot(toBolt,toBolt))));
                        glow = shape.w * (0.12 + 0.38 * pow(aim,4) + 0.72 * pow(aim,24));
                    }
                    int steps = _Steps >> 1;
                    float stepM = (end - begin) / steps;
                    // Keep billows close to world proportions in tall convection.
                    float3 scale = float3(0.47, 0.47 * clamp(cell.w / shape.x, 0.82, 2.8), 0.47);
                    [loop] for (int i = 0; i < steps; i++)
                    {
                        if (result.a > 0.985) break;
                        float t = begin + (i + jitter) * stepM;
                        float3 p = o + v * t;
                        float3 q = p * scale + shape.y;
                        float h = saturate(p.y * 0.5 + 0.5);
                        float billows = detail(q);
                        float d = saturate((0.88 - dot(p,p) + (billows - 0.5) * 1.95) * 4.6) * shape.z;
                        d *= smoothstep(28, 120, t);
                        if (d < 0.003) continue;
                        float3 lit = p + _Sun.xyz * 0.19;
                        float3 toward = q + _Sun.xyz * scale * 0.18;
                        float blocker = baseNoise(toward) * 0.65 + baseNoise(toward.zxy * 3.27 + 0.09) * 0.35;
                        float shadow = saturate(0.76 - dot(lit,lit) + (blocker - 0.5) * 1.65
                            + 0.28 * (billows - 0.5));
                        float emission = glow;
                        if (_Darkness > 0.001 || glow > 0.001)
                        {
                            float billow = baseNoise(q.zxy * 5.6 + blocker * 0.3);
                            shadow *= 1 - _Darkness * saturate(billow * 2.40 - 0.64);
                            emission *= 0.24 + billow * 1.28;
                        }
                        scatter(result,d * stepM * cell.w * 7.8,h,shadow + 0.18 * (1-h),phase,emission,t);
                    }
                }
            }

            // A coarse, wind-advected density field fills the horizon without
            // a per-cloud loop or any additional simulated storm cells.
            void banks(inout float4 result, float3 dir, float startM, float limit, float phase, float jitter)
            {
                if (_Banks.z <= 0 || result.a > 0.98 || _Veil >= 1 || limit <= 6600) return;
                float dy = abs(dir.y) < 0.00001 ? 0.00001 : dir.y;
                float2 hits = _Banks.xy / dy;
                float begin = max(max(startM,6600),min(hits.x,hits.y));
                float end = min(min(limit,38000),max(hits.x,hits.y));
                if (end <= begin) return;
                float thickness = _Banks.y - _Banks.x;
                int steps = _Steps > 40 ? 12 : 8;
                float stride = (end - begin) / steps;
                [loop] for (int k = 0; k < steps; k++)
                {
                    if (result.a > 0.98) break;
                    float t = begin + (k + lerp(0.5,jitter,0.43)) * stride;
                    float3 p = dir * t;
                    float h = saturate((p.y - _Banks.x) / thickness);
                    float3 q = (p + _BankEye.xyz) * float3(0.000102,0.00019,0.000102);
                    float n = baseNoise(q) * 0.72 + baseNoise(q.zxy * 3.18) * 0.28;
                    float edge = saturate(min(h,1-h) * 5);
                    float amount = saturate((n - 0.54 + 0.095 * _Banks.z - 0.15 * h) * 7) * edge;
                    float fade = smoothstep(6600,10600,t) * (1 - smoothstep(26500,38000,t));
                    float optical = amount * fade * (1 - _Veil) * _Banks.z * stride * 0.00048;
                    if (optical > 0.001)
                        scatter(result,optical,h,0.58 * (1-h) + (n-0.5),phase,0,t);
                }
            }

            float4 march(ScreenVertex input) : SV_Target
            {
                float2 uv = input.uv;
                float2 xy = uv * 2 - 1;
                #if UNITY_UV_STARTS_AT_TOP
                    // URP flips the camera projection on intermediate targets.
                    // Depth UV stays in texture space, the view ray does not.
                    xy.y *= -_ProjectionParams.x;
                #endif
                float3 rawDir = _RayZ.xyz + xy.x * _RayX.xyz + xy.y * _RayY.xyz;
                float rayLen = length(rawDir);
                float3 dir = rawDir / rayLen;
                float depth = distanceZ(uv);
                // Resolve the pilot's own silhouette at full resolution in COMPOSITE.
                if (depth < 35) depth = _Far;
                float limit = min(depth * rayLen, _Far);
                // Crest can draw its surface after the opaque depth copy.
                if (dir.y < -0.0001 && _SeaFog.x > 0)
                    limit = min(limit, -_SeaFog.x / dir.y);
                float phase = 0.38 * pow(saturate(dot(dir,_Sun.xyz)), 14);
                float jitter = frac(52.982 * frac(dot(input.pos.xy, float2(0.06711056,0.00583715))));
                jitter = lerp(0.18,0.82,jitter);
                float4 result = 0;
                // A tower can protrude through the deck. Integrate the near section
                // first and then composite the layer, rather than hiding its anvil.
                bool inDeck = _Deck.x < 0 && _Deck.y >= 0;
                if (inDeck) deck(result,dir,limit,phase,jitter);
                float cellLimit = limit;
                if (_Deck.z >= 0.002 && !inDeck)
                {
                    if (_Deck.y < 0 && dir.y < -0.0001) cellLimit = min(limit,_Deck.y / dir.y);
                    if (_Deck.x >= 0 && dir.y > 0.0001) cellLimit = min(limit,_Deck.x / dir.y);
                }
                cells(result,dir,0,cellLimit,phase,jitter);
                // Sub-pixel holes in the noisy cell boundary must not expose
                // distant sky. Fill only the remaining transmission beyond 180 m.
                if (_Veil > 0 && result.a < 1)
                {
                    float3 mist = lerp(_Shade.rgb,_Light.rgb,0.29 + 0.1 * dir.y);
                    mist += _Deck.w * float3(0.31,0.38,0.51);
                    float a = smoothstep(180,1050,limit) * _Veil;
                    result += (1 - result.a) * a * float4(mist,1);
                }
                banks(result,dir,0,cellLimit,phase,jitter);
                if (!inDeck) deck(result,dir,limit,phase,jitter);
                // Clear patches of a broken deck still reveal cells beyond the slab.
                if (cellLimit < limit && result.a <= 0.985)
                {
                    cells(result,dir,cellLimit,limit,phase,jitter);
                    banks(result,dir,cellLimit,limit,phase,jitter);
                }
                // Integrate the linear density ramp along the visible part of the
                // ray. A horizontal view at the layer edge fades continuously.
                if (_SeaFog.y > 0 && limit > 35)
                {
                    float dy = abs(dir.y) < 0.00001 ? 0.00001 : dir.y;
                    float baseT = (-20 - _SeaFog.x) / dy;
                    float topT = (650 - _SeaFog.x) / dy;
                    float startT = max(35, min(baseT, topT));
                    float endT = min(limit, max(baseT, topT));
                    float midY = _SeaFog.x + dy * (startT + endT) * 0.5;
                    float path = max(0, endT - startT) * saturate(1 - midY / 650);
                    float opacity = 1 - exp2(-path * _SeaFog.y / 360);
                    float3 fog = lerp(_Shade.rgb, _Light.rgb, 0.76 + phase * 0.4);
                    // When looking down from above, clouds occlude the mist.
                    float behind = smoothstep(400,650,_SeaFog.x);
                    result = result * (1 - opacity * (1 - behind))
                        + float4(fog,1) * opacity * (1 - behind * result.a);
                }
                float air = (1 - exp2(-limit * 0.000095)) * _Haze;
                float lowSky = (1 - smoothstep(0, 0.34, abs(dir.y))) * smoothstep(0, 2200, _Deck.x);
                float across = smoothstep(5000, 42000, limit) * saturate(_Deck.z * 0.82);
                air = lerp(air, 0.97, lowSky * across);
                float3 haze = lerp(_Shade.rgb, _Light.rgb * float3(0.74,0.84,1), 0.56);
                result += (1 - result.a) * air * float4(haze, 1);
                return result;
            }
            ENDHLSL
        }
        Pass
        {
            Name "COMPOSITE"
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex fullscreen
            #pragma fragment compose
            #pragma target 4.5
            Texture2D<half4> _WWVolume;
            SamplerState sampler_WWVolume;
            float4 _WWPixel;
            float3 _WWTransmission; // distant world, cockpit and near airframe
            half4 compose(ScreenVertex input) : SV_Target
            {
                float depth = distanceZ(input.uv);
                // Drawn before HUD and precipitation. A nearby surface has no
                // intervening cloud, but it is still in the deck's shadow.
                float nearLight = lerp(_WWTransmission.y, _WWTransmission.z, smoothstep(1.5, 6, depth));
                float fill = lerp(nearLight, _WWTransmission.x, smoothstep(25, 85, depth));
                if (depth < 35) return half4(0, 0, 0, 1 - fill);
                float2 d = _WWPixel.xy * 0.42;
                half4 c = _WWVolume.SampleLevel(sampler_WWVolume, input.uv, 0);
                half4 n = _WWVolume.SampleLevel(sampler_WWVolume, input.uv + d, 0)
                        + _WWVolume.SampleLevel(sampler_WWVolume, input.uv - d, 0)
                        + _WWVolume.SampleLevel(sampler_WWVolume, input.uv + float2(d.x,-d.y), 0)
                        + _WWVolume.SampleLevel(sampler_WWVolume, input.uv - float2(d.x,-d.y), 0);
                half4 cloud = (c * 0.44h + n * 0.14h) * smoothstep(35, 110, depth);
                // Multiply only transmitted world light. Cloud scattering and
                // the internal lightning glow already include their own lighting.
                cloud.a = 1 - (1 - cloud.a) * fill;
                return cloud;
            }
            ENDHLSL
        }
        Pass
        {
            Name "GLASS"
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex glassVert
            #pragma fragment glassFrag
            #pragma target 4.5
            Texture2D<half4> _WWScene;
            SamplerState sampler_WWScene;
            float _WWGlint;
            struct vertex { float4 position : POSITION; float4 uv : TEXCOORD0; float4 data : TEXCOORD1; };
            struct interpolator { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; float4 data : TEXCOORD1; float2 scene : TEXCOORD2; float radius : TEXCOORD3; };
            interpolator glassVert(vertex v)
            {
                interpolator o;
                o.pos = float4(v.position.xy,0.5,1);
                o.uv = v.uv;
                o.radius = v.position.z;
                o.data = v.data;
                o.scene = v.position.xy * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                o.scene.y = 1 - o.scene.y;
                #endif
                return o;
            }
            half4 glassFrag(interpolator i) : SV_Target
            {
                // Local +Y points along the motion. The taper behind the head
                // becomes a thin rivulet with a weaker refractive normal.
                float2 p = i.uv.xy;
                float tail = saturate((-p.y - 0.25) * i.data.z);
                float width = lerp(0.40, 0.045, tail);
                float2 bulb = float2(p.x, p.y * lerp(1, 0.84, saturate(1 - i.data.z)));
                float head = length(bulb);
                float stream = p.x + 0.14 * sin(p.y * 1.35) * smoothstep(0.8, 3, -p.y);
                float trail = max(abs(stream) / width, tail);
                float r = p.y < 0 ? min(head, trail) : head;
                float edge = clamp(fwidth(r), 0.055, 0.8);
                float alpha = (1 - smoothstep(1-edge, 1+edge, r)) * i.data.w;
                float bead = 1 - smoothstep(0.82, 1.14, head);
                alpha *= lerp((1 - tail) * 0.56, 1, bead);
                clip(alpha - 0.004);
                float2 dn = lerp(float2(clamp(stream / width, -1, 1) * 0.38, 0), bulb, bead);
                float2 n = dn.x * i.uv.zw + dn.y * i.data.xy;
                float2 offset = n * float2(_ScreenParams.y / _ScreenParams.x, 1);
                #if UNITY_UV_STARTS_AT_TOP
                offset.y *= -1;
                #endif
                float2 uv = clamp(i.scene - offset * (0.003 + 1.57 * i.radius), 0.001, 0.999);
                // Reject both ends of the ray near instruments and window frames.
                alpha *= smoothstep(1.4, 3.2, min(distanceZ(i.scene), distanceZ(uv)));
                half3 bg = _WWScene.SampleLevel(sampler_WWScene, uv, 0).rgb;
                float glint = pow(saturate(1 - length(n - float2(-0.31,0.49))), 7);
                float rim = smoothstep(0.52, 0.98, r);
                half3 col = bg * (1 - rim * 0.37 - 0.11 * n.y)
                    + (glint + rim * saturate(-n.y) * 0.38) * _WWGlint * half3(0.85,0.95,1);
                return half4(col,alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
