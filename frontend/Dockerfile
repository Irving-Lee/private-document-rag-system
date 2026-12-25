# Vault web UI image (Next.js standalone output; ADR-0018).
# Build from the repository root:  docker build -f frontend/Dockerfile -t private-rag-web .
# NEXT_PUBLIC_API_BASE_URL is read in the browser, so it is fixed at build time; the default
# http://localhost:5000 works when the API is published on the host's port 5000.
ARG NEXT_PUBLIC_API_BASE_URL=http://localhost:5000
FROM node:22-alpine AS build
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1 \
    NEXT_PUBLIC_API_BASE_URL=${NEXT_PUBLIC_API_BASE_URL}
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend ./
RUN npm run build

FROM node:22-alpine
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    HOSTNAME=0.0.0.0 \
    PORT=3000
COPY --from=build --chown=node:node /app/.next/standalone ./
COPY --from=build --chown=node:node /app/.next/static ./.next/static
COPY --from=build --chown=node:node /app/public ./public
USER node
EXPOSE 3000
CMD ["node", "server.js"]
