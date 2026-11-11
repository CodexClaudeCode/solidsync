# Used by `fly deploy` (built on Fly's servers, no local Docker needed). No other Dockerfile exists.
FROM node:24-slim
RUN apt-get update && apt-get install -y --no-install-recommends rclone ca-certificates && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --omit=dev
COPY src ./src
COPY public ./public
COPY deploy ./deploy
ENV PORT=8080 SOLIDSYNC_DATA=/data
EXPOSE 8080
CMD ["sh", "deploy/entrypoint.sh"]
