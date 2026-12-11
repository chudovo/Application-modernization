# The old server, as close as an image gets: PHP 5.6 as an Apache module, the mysql extension.
FROM php:5.6-apache
RUN docker-php-ext-install mysql
COPY php.ini /usr/local/etc/php/php.ini
COPY htdocs/ /var/www/html/
