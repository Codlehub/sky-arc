# Сервер Sky Arc 2D: кооператив, рекорды, облачное сохранение, проверка покупок, аналитика. Зависимостей нет — только Node.
# Сборка из корня проекта:   docker build -t skyarc-server server
# Запуск:                    docker run -d --name skyarc --restart unless-stopped -p 8790:8790 -v skyarc-data:/data -e TRUST_PROXY=1 -e ADMIN_KEY=... skyarc-server
# Каталог /data — всё, что сервер хранит (рекорды, облачные сохранения, журнал покупок, события): ему нужен постоянный том.
# Переменные окружения и HTTPS — в server/README.md.
FROM node:22-alpine
ENV NODE_ENV=production PORT=8790 HOST=0.0.0.0 DATA_DIR=/data
WORKDIR /app
COPY *.js topup.html topup.css ./
RUN mkdir -p /data && chown node:node /data
USER node
VOLUME /data
EXPOSE 8790
HEALTHCHECK --interval=30s --timeout=5s --start-period=5s --retries=3 \
  CMD node -e "fetch('http://127.0.0.1:'+(process.env.PORT||8790)+'/healthz').then(r=>process.exit(r.ok?0:1),()=>process.exit(1))"
CMD ["node", "coop_server.js"]
