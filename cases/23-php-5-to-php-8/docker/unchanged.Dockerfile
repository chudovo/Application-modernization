# The old files, copied without a change onto PHP 8.5. For the record: what happens if only the server is upgraded.
FROM php:8.5-apache
RUN docker-php-ext-install mysqli pdo_mysql
COPY first-port/php.ini /usr/local/etc/php/php.ini
COPY before/htdocs/ /var/www/html/
