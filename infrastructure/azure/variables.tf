variable "location" {
  description = "Azure region, selected after availability and cost review."
  type        = string
}

variable "name_suffix" {
  description = "Unique 3-6 character lowercase suffix for globally unique Azure names."
  type        = string

  validation {
    condition     = can(regex("^[a-z0-9]{3,6}$", var.name_suffix))
    error_message = "name_suffix must contain 3-6 lowercase letters or numbers."
  }
}

variable "project_name" {
  description = "Short project identifier used in resource names."
  type        = string
  default     = "cim"

  validation {
    condition     = can(regex("^[a-z][a-z0-9]{1,11}$", var.project_name))
    error_message = "project_name must be 2-12 lowercase alphanumeric characters and start with a letter."
  }
}

variable "environment" {
  description = "Deployment environment."
  type        = string
  default     = "dev"

  validation {
    condition     = can(regex("^[a-z][a-z0-9]{0,3}$", var.environment))
    error_message = "environment must be 1-4 lowercase alphanumeric characters and start with a letter."
  }
}

variable "aks_node_vm_size" {
  description = "AKS system node VM size. Confirm regional availability and quota before deployment."
  type        = string
  default     = "Standard_D2as_v5"
}

variable "sql_admin_username" {
  description = "Temporary SQL administrator login for initial provisioning."
  type        = string
  default     = "cimadmin"
}

variable "sql_admin_password" {
  description = "SQL administrator password. Supply locally through TF_VAR_sql_admin_password."
  type        = string
  sensitive   = true

  validation {
    condition     = length(var.sql_admin_password) >= 16
    error_message = "The SQL administrator password must contain at least 16 characters."
  }
}
