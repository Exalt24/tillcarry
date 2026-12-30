#!/bin/sh
# First start: run SuiteCRM's CLI installer, create the OAuth2 keys and one API client. Then serve.
set -eu
cd /var/www/html

as_web() {
    su -s /bin/sh www-data -c "$1"
}

if [ ! -f .lab-installed ]; then
    as_web "php bin/console suitecrm:app:install --no-interaction \
        -u admin -p '$ADMIN_PASSWORD' \
        -U '$DB_USER' -P '$DB_PASSWORD' -H '$DB_HOST' -N '$DB_NAME' \
        -S '$SITE_URL' -d no"

    keys=public/legacy/Api/V8/OAuth2
    openssl genrsa -out "$keys/private.key" 2048
    openssl rsa -in "$keys/private.key" -pubout -out "$keys/public.key"
    chmod 600 "$keys/private.key" "$keys/public.key"
    chown www-data:www-data "$keys/private.key" "$keys/public.key"

    as_web "php /opt/lab/create-api-client.php"
    touch .lab-installed
fi

exec apache2-foreground
