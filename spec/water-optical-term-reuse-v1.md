# 水の光学共通値・明示再利用 v1

公開 `WaterSurfaceAppearance.ReuseOpticalTerms` は既定 false。false では従来の Shader IR／生成 Source／光学 blend の宣言順を維持する。true は Color で fallback と accepted の Beer-Lambert transmittance を各1回、同 Fresnel 値を1回宣言し、同じ IR 値を透過・散乱・反射に渡す。独自 Shader 言語、Sample 専用 backend、Pass、History、buffer は追加しない。

元の `exp(-min(absorption*distance,80))`、`pow((ior-1)/(ior+1),2)`、Fresnel の演算順、光学 radiance の blend、foam と reflection convention を維持する。`signal.z` は公開 Component で取得するため、true 時だけ既存 IR27／numeric component capability を使用する。Native は元の blend 1宣言を3宣言へ置き換える（増分2）。32 Native／4096 IR／8 Shader resource 等の既存上限は引き上げない。

transmittance、Fresnel、返値を checked Divide で検査する。fallback path／radiance／donor confidence の callback、同 View donor の depth／ray 検査、inactive／clear pixel の eager 検査を残す。未使用に見える fallback の tracing や terrain read を暗黙に削除しない。候補失敗では旧 owner を保持する。Diagnostic は従来の confidence／path 等を表示し、未観測の新 optical term は宣言しない。

この変更は候補 Cook を要する構造変更であり、実性能は同 Product の false／true／false 比較で判断する。Shader compiler の CSE が既に同じ式をまとめていた場合、GPU の改善を保証しない。Source の共通値宣言、代表実 GPU の同値性、拒否と旧版保持、性能・一般品質・全 Target の認証は分けて記録する。
