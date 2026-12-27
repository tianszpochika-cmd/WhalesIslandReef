// 根据 contracts/openapi/v1.yaml 生成。请运行 npm run generate，禁止手改。
export interface paths {
    "/health": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /** 存活探针（部署/容器健康检查用） */
        get: {
            parameters: {
                query?: never;
                header?: never;
                path?: never;
                cookie?: never;
            };
            requestBody?: never;
            responses: {
                /** @description OK */
                200: {
                    headers: {
                        [name: string]: unknown;
                    };
                    content: {
                        "application/json": {
                            /** @enum {string} */
                            status?: "ok";
                            version?: string;
                        };
                    };
                };
            };
        };
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/auth/steam": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * Steam 关联登录（主账号）
         * @description 客户端用 Steam 鉴权票据换取服务端会话；[待定] 回调细节需 Steamworks 账号就绪
         */
        post: {
            parameters: {
                query?: never;
                header?: never;
                path?: never;
                cookie?: never;
            };
            requestBody: {
                content: {
                    "application/json": {
                        auth_ticket?: string;
                    };
                };
            };
            responses: {
                /** @description 会话令牌 */
                200: {
                    headers: {
                        [name: string]: unknown;
                    };
                    content: {
                        "application/json": {
                            access_token?: string;
                            refresh_token?: string;
                        };
                    };
                };
            };
        };
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/auth/email": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /** 邮箱注册/登录（官网用户） */
        post: {
            parameters: {
                query?: never;
                header?: never;
                path?: never;
                cookie?: never;
            };
            requestBody: {
                content: {
                    "application/json": {
                        /** Format: email */
                        email?: string;
                        password?: string;
                    };
                };
            };
            responses: {
                /** @description 会话令牌 */
                200: {
                    headers: {
                        [name: string]: unknown;
                    };
                    content?: never;
                };
            };
        };
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/agent/chat": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * 游戏内对话唯一入口
         * @description 客户端携带 JWT 调用；服务端依次执行：鉴权 → 配额校验 → LLM 网关路由 （本地 Ollama 优先 → 云端兜底）→ 计量 → 扣减余额 → 流式返回。
         */
        post: {
            parameters: {
                query?: never;
                header?: never;
                path?: never;
                cookie?: never;
            };
            requestBody: {
                content: {
                    "application/json": {
                        /** @description 船员实例 ID */
                        crew_id: string;
                        player_input: string;
                        /** @description [待定] 客户端侧 Persona+记忆快照或改为服务端拉取 */
                        persona_snapshot?: string;
                    };
                };
            };
            responses: {
                /** @description AgentReply（契约见 agent-reply.schema.json） */
                200: {
                    headers: {
                        /** @description 可选降级提示。model 为模型提议，template 为中性模板。不得据此判定动作、计费或身份。 */
                        "X-WIR-Reply-Source"?: "model" | "template";
                        [name: string]: unknown;
                    };
                    content: {
                        "application/json": components["schemas"]["agent-reply.schema"];
                    };
                };
                /** @description 点数余额不足（可降级本地/模板对话） */
                402: {
                    headers: {
                        [name: string]: unknown;
                    };
                    content?: never;
                };
                /** @description 超过限流（RPM/TPM） */
                429: {
                    headers: {
                        [name: string]: unknown;
                    };
                    content?: never;
                };
            };
        };
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/wallet": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        /** 玩家点数余额与用量（用户中心/游戏内展示） */
        get: {
            parameters: {
                query?: never;
                header?: never;
                path?: never;
                cookie?: never;
            };
            requestBody?: never;
            responses: {
                /** @description 玩家点数余额与用量 */
                200: {
                    headers: {
                        [name: string]: unknown;
                    };
                    content: {
                        "application/json": {
                            /** @description 玩家点数余额 */
                            points_balance?: number;
                            /** @description 本月已消耗上游 token */
                            monthly_usage_tokens?: number;
                            /** @description 本月额度 [待定] */
                            monthly_limit_tokens?: number;
                        };
                    };
                };
            };
        };
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/billing/orders": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        /**
         * 创建购买点数订单（Steam 钱包 / 官网支付）
         * @description [待定] 定价模型与支付渠道（Steam 钱包 webhook / 微信 / 支付宝）待 token 商业模型定稿
         */
        post: {
            parameters: {
                query?: never;
                header?: never;
                path?: never;
                cookie?: never;
            };
            requestBody: {
                content: {
                    "application/json": {
                        /** @description 点数套餐 ID [待定] */
                        plan?: string;
                    };
                };
            };
            responses: {
                /** @description 支付参数（渠道相关） */
                200: {
                    headers: {
                        [name: string]: unknown;
                    };
                    content?: never;
                };
            };
        };
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
}
export type webhooks = Record<string, never>;
export interface components {
    schemas: {
        /**
         * AgentReply
         * @description LLM 结构化输出契约：游戏客户端解析与服务端校验共用。与 game/AgentCore/AgentModels.cs 的 AgentReply 一一对应。
         */
        "agent-reply.schema": {
            /** @description 船员说话内容（1-2 句，≤30 汉字，由 Persona 约束） */
            speech: string;
            /**
             * @description 情绪，驱动表情/语音语调/UI 表现
             * @enum {string}
             */
            emotion: "neutral" | "suspicious" | "happy" | "angry" | "sad" | "afraid";
            /** @description 对船长好感变化量，强逻辑层据此更新 CrewStats.Affinity */
            affinity_change: number;
            /**
             * @description 动作名（P2A），游戏侧注册表；none 表示无动作。动作清单见 docs/game/ACTIONS.md（待需求文档定稿）
             * @default none
             */
            action: string;
            /**
             * @description 动作参数，如 ["main", "fast"]
             * @default []
             */
            action_args?: string[];
        };
    };
    responses: never;
    parameters: never;
    requestBodies: never;
    headers: never;
    pathItems: never;
}
export type $defs = Record<string, never>;
export type operations = Record<string, never>;
