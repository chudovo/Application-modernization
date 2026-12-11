FROM php:8.5-apache
RUN docker-php-ext-install mysqli
COPY php.ini /usr/local/etc/php/php.ini
COPY htdocs/ /var/www/html/
