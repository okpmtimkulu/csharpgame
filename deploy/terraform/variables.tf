variable "subscription_id" {
  description = "Azure subscription to deploy to."
  type        = string
}

variable "cluster_admin_group_id" {
  description = "Object id of the Entra group that may administer the cluster."
  type        = string
}

variable "location" {
  description = "Azure region for every resource."
  type        = string
  default     = "southafricanorth"
}

variable "name" {
  description = "Short name that the other names start with. Lower-case letters and digits."
  type        = string
  default     = "golive"

  validation {
    condition     = can(regex("^[a-z][a-z0-9]{2,11}$", var.name))
    error_message = "Use 3 to 12 lower-case letters and digits, and start with a letter."
  }
}

variable "node_size" {
  description = "Size of the nodes. The studio needs 2 CPUs to compile at a pleasant speed."
  type        = string
  default     = "Standard_D2as_v5"
}
