FROM php:8.6-cli
RUN apt-get update && apt-get install -y --no-install-recommends git unzip libpq-dev libzip-dev && rm -rf /var/lib/apt/lists/* \
 && docker-php-ext-install pdo_pgsql pdo_mysql pcntl zip bcmath \
 && pecl install redis && docker-php-ext-enable redis
COPY --from=composer:2 /usr/bin/composer /usr/bin/composer
WORKDIR /app
