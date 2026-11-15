FROM node:24-alpine
WORKDIR /app

COPY package.json package-lock.json ./
RUN npm ci

COPY . .

RUN chmod +x docker/web-entrypoint.sh

EXPOSE 5173
CMD ["./docker/web-entrypoint.sh"]
