# =============================================================================
# Sidecar "assistente" do portal: Node 22 + Claude Code (npm) + MCP do banco.
# Imagem: ghcr.io/<owner>/gow-garage-portal-assistente (workflow release do portal)
# =============================================================================
FROM node:22-bookworm-slim
WORKDIR /opt/assistente
COPY package.json package-lock.json ./
RUN npm ci --omit=dev --no-audit --no-fund && npm cache clean --force
ENV PATH=/opt/assistente/node_modules/.bin:$PATH \
    HOME=/home/assistente \
    NODE_ENV=production \
    DISABLE_AUTOUPDATER=1 \
    CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1
COPY server.mjs mcp-banco.mjs mcp.json prompt-sistema.md ./
# usuário "node" (UID 1000) da imagem; HOME é um emptyDir no pod
RUN mkdir -p /home/assistente && chown node:node /home/assistente
USER 1000
EXPOSE 8090
CMD ["node", "server.mjs"]
