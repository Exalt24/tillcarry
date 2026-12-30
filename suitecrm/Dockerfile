# SuiteCRM from the official release zip, checked against its published SHA-256.
FROM php:8.3-apache-bookworm

ARG SUITECRM_VERSION=8.10.4
ARG SUITECRM_SHA256=56048048c07be8ed88006fbdf1802fe31568a8a80f4f72963e9374bf19451556

RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      unzip openssl libicu-dev libzip-dev libpng-dev libjpeg62-turbo-dev libfreetype6-dev \
      libxml2-dev libldap2-dev libonig-dev \
 && docker-php-ext-configure gd --with-freetype --with-jpeg \
 && docker-php-ext-install -j"$(nproc)" mysqli pdo_mysql intl zip gd soap bcmath ldap opcache \
 && a2enmod rewrite \
 && rm -rf /var/lib/apt/lists/*

RUN curl -fsSL -o /tmp/suitecrm.zip \
      "https://github.com/SuiteCRM/SuiteCRM-Core/releases/download/v${SUITECRM_VERSION}/SuiteCRM-${SUITECRM_VERSION}.zip" \
 && echo "${SUITECRM_SHA256}  /tmp/suitecrm.zip" | sha256sum -c - \
 && unzip -q /tmp/suitecrm.zip -d /var/www/html \
 && rm /tmp/suitecrm.zip \
 && chown -R www-data:www-data /var/www/html

COPY docker/apache.conf /etc/apache2/sites-available/000-default.conf
COPY docker/php.ini /usr/local/etc/php/conf.d/suitecrm.ini
COPY docker/create-api-client.php /opt/lab/create-api-client.php
COPY docker/start.sh /opt/lab/start.sh

CMD ["sh", "/opt/lab/start.sh"]
