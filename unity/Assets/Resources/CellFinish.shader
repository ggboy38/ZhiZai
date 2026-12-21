Shader "ZhiZai/CellFinish"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            float4 _Box0, _Box1;
            half _Contact0, _Contact1, _Lamp;
            half contact(float2 p, float4 box)
            {
                float2 gap=max(abs(p-box.xy)-box.zw,0);
                return 1-smoothstep(0,.048,length(gap));
            }

            struct InData {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                half4 color : COLOR;
                half2 finish : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 tint : COLOR0;
                half2 finish : TEXCOORD2;
                SHADOW_COORDS(3)
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings vert(InData v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Varyings,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.tint=v.color;
                o.finish=v.finish;
                TRANSFER_SHADOW(o);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 n=normalize(i.normal);
                half3 V=normalize(_WorldSpaceCameraPos.xyz-i.world);
                half3 R=reflect(-V,n);
                half metal=i.tint.a;
                half rough=i.finish.x;
                half3 albedo=i.tint.rgb;
                half3 L=normalize(_WorldSpaceLightPos0.xyz);
                half shadow=SHADOW_ATTENUATION(i);
                half lambert=saturate(dot(n,L))*shadow;
                half3 ambient=lerp(half3(.38,.42,.47),half3(.64,.68,.71),n.y*.5+.5);
                half rim=saturate(dot(n,half3(.46,.44,.77)));
                half3 lit=albedo*(ambient + half3(.53,.48,.40)*lambert + half3(.16,.21,.23)*rim);
                half glossy=1-rough;
                half edge=pow(1-saturate(dot(V,n)),4);
                half a=smoothstep(.91-rough*.12,.99,dot(R,normalize(half3(-.42,.85,-.35))));
                half band=1-smoothstep(.05,.09+rough*.42,abs(R.y-.53));
                half sheen=pow(saturate(dot(R,L)),max(4,glossy*96))*shadow;
                half3 env=half3(.65,.84,1.0)*(band*.48+a*.48+edge*.32)+sheen*.72;
                lit=lit*(1-.16*metal)+env*glossy*(.14+.55*metal);
                lit+=albedo*i.finish.y*.38;
                float3 cell=i.world-float3(0,.88,1.05);
                if(_Lamp>0)
                {
                    half ao=max(contact(cell.xz,_Box0)*_Contact0,contact(cell.xz,_Box1)*_Contact1);
                    lit*=1-.52*ao*(1-smoothstep(.002,.015,abs(cell.y)));
                    if(abs(cell.x+.66)<.027 && abs(cell.z-.785)<.027 && cell.y>.357 && cell.y<.522)
                        lit*=abs(cell.y-_Lamp)<.025 ? 1.65 : .32;
                }
                lit*=1-.28*smoothstep(1.4,3.2,length(cell.xz))*(1-smoothstep(-.95,.84,cell.y));
                // Local contact darkening under the plinth and base.
                half onfloor=1-smoothstep(-.88,-.85,cell.y);
                float2 edgeDist=max(abs(cell.xz-float2(0,.34))-float2(.64,.445),0);
                lit*=1-onfloor*.56*(1-smoothstep(0,.35,length(edgeDist)));
                lit*=1-.31*(1-smoothstep(.04,.14,length(cell.xz)))*(1-smoothstep(.002,.026,abs(cell.y)));
                half haze=smoothstep(1.55,6.5,length(cell.xz));
                lit=lerp(lit,half3(.18,.25,.32),haze*.41);
                #ifndef UNITY_COLORSPACE_GAMMA
                    lit=GammaToLinearSpace(lit);
                #endif
                return half4(lit,1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
    Fallback "Diffuse"
}
