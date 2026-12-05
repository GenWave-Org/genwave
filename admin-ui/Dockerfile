FROM node:26-alpine AS deps
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci

FROM node:26-alpine AS builder
WORKDIR /app
COPY --from=deps /app/node_modules ./node_modules
COPY . .
# next.config.ts rewrites() (/api/* -> backend) are serialized at BUILD time, so BACKEND_URL must be
# present here, not just at runtime. In this compose the backend is always the `api` service.
ARG BACKEND_URL=http://api:8080
ENV BACKEND_URL=$BACKEND_URL
# gh-#7: the version footer's stamp. NEXT_PUBLIC_* vars are inlined by `next build`, so GW_VERSION
# must be an ENV in THIS stage; the default keeps a plain `docker compose build` working and shows
# as "0.0.0-dev" in the footer. build.sh and release.yml thread the git-describe/tag value in.
ARG GW_VERSION=0.0.0-dev
ENV NEXT_PUBLIC_GW_VERSION=$GW_VERSION
RUN npm run build

FROM node:26-alpine AS runner
WORKDIR /app
ENV NODE_ENV=production
# Next.js standalone server.js binds to the HOSTNAME env var; Docker sets HOSTNAME to the container
# ID, so without this it listens only on the container's eth0 IP and the healthcheck's localhost
# probe is refused. Pin to 0.0.0.0 (all interfaces, incl. loopback).
ENV HOSTNAME=0.0.0.0
ENV PORT=3000
COPY --from=builder /app/.next/standalone ./
COPY --from=builder /app/.next/static ./.next/static
COPY --from=builder /app/public ./public
# Not root (gh-#272 step 3): the base image's `node` user (uid 1000). The app files stay root-owned and
# read-only to it; nothing writes at runtime (no image optimisation or ISR cache is configured).
USER node
EXPOSE 3000
CMD ["node", "server.js"]
