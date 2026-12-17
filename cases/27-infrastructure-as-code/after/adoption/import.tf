# Used once, on the server that was built by hand (scripts/adopt.sh copies this file next to
# main.tf, applies and removes it). Each block tells Terraform: this object already exists, it is
# the resource of that name, take it over instead of creating it.

variable "existing" {
  description = "Docker IDs of the objects on the server, collected by scripts/adopt.sh."
  type = object({
    network = string
    db      = string
    app     = string
    proxy   = string
  })
}

# Kept as they are: the network, the volume with the orders, and everything inside PostgreSQL.
import {
  to = docker_network.shop
  id = var.existing.network
}

import {
  to = docker_volume.pgdata
  id = "${var.name}-pgdata"
}

import {
  to = postgresql_role.app
  id = "shop_app"
}

import {
  to = postgresql_role.report
  id = "shop_report"
}

import {
  to = postgresql_database.shop
  id = "shop"
}

import {
  to = postgresql_extension.pg_trgm
  id = "shop.pg_trgm"
}

# Taken over and then replaced: the three containers. A container cannot be changed into what
# main.tf describes, so Terraform removes each one and starts its own. They hold no data.
import {
  to = docker_container.db
  id = var.existing.db
}

import {
  to = docker_container.app
  id = var.existing.app
}

import {
  to = docker_container.proxy
  id = var.existing.proxy
}
