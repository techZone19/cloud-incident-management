
data "azurerm_client_config" "current" {}

locals {
  base_name    = "${var.project_name}-${var.environment}-${var.name_suffix}"
  compact_name = replace(local.base_name, "-", "")

  tags = {
    project     = "cloud-incident-management"
    environment = var.environment
    managed_by  = "terraform"
  }
}

resource "azurerm_resource_group" "main" {
  name     = "rg-${local.base_name}"
  location = var.location
  tags     = local.tags
}

resource "azurerm_container_registry" "main" {
  name                          = "acr${local.compact_name}"
  resource_group_name           = azurerm_resource_group.main.name
  location                      = azurerm_resource_group.main.location
  sku                           = "Basic"
  admin_enabled                 = false
  public_network_access_enabled = true
  tags                          = local.tags
}

resource "azurerm_log_analytics_workspace" "main" {
  name                = "law-${local.base_name}"
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  sku                 = "PerGB2018"
  retention_in_days   = 30
  daily_quota_gb      = 0.1
  tags                = local.tags
}

resource "azurerm_application_insights" "main" {
  name                = "appi-${local.base_name}"
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  application_type    = "web"
  workspace_id        = azurerm_log_analytics_workspace.main.id

  daily_data_cap_in_gb = 0.1
  retention_in_days    = 30

  tags = local.tags
}

resource "azurerm_servicebus_namespace" "main" {
  name                = "sb-${local.base_name}"
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  sku                 = "Standard"
  minimum_tls_version = "1.2"
  tags                = local.tags
}

resource "azurerm_servicebus_topic" "incident_created" {
  name         = "incident-created"
  namespace_id = azurerm_servicebus_namespace.main.id

  default_message_ttl          = "PT1H"
  requires_duplicate_detection = false
}

resource "azurerm_servicebus_subscription" "incident_processing" {
  name     = "incident-processing"
  topic_id = azurerm_servicebus_topic.incident_created.id

  lock_duration                        = "PT1M"
  max_delivery_count                   = 10
  dead_lettering_on_message_expiration = false
  default_message_ttl                  = "PT1H"
}

resource "azurerm_mssql_server" "main" {
  name                          = "sql-${local.base_name}"
  resource_group_name           = azurerm_resource_group.main.name
  location                      = azurerm_resource_group.main.location
  version                       = "12.0"
  administrator_login           = var.sql_admin_username
  administrator_login_password  = var.sql_admin_password
  minimum_tls_version           = "1.2"
  public_network_access_enabled = false
  tags                          = local.tags
}

resource "azurerm_mssql_database" "main" {
  name                 = "cloud-incident-management"
  server_id            = azurerm_mssql_server.main.id
  sku_name             = "Basic"
  max_size_gb          = 2
  storage_account_type = "Local"
  tags                 = local.tags
}

resource "azurerm_key_vault_secret" "incident_worker_sql_connection" {
  name         = "incident-worker-sql-connection-string"
  key_vault_id = azurerm_key_vault.main.id

  value_wo = format(
    "Server=tcp:%s,1433;Initial Catalog=%s;Persist Security Info=False;User ID=%s;Password=%s;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;",
    azurerm_mssql_server.main.fully_qualified_domain_name,
    azurerm_mssql_database.main.name,
    var.sql_admin_username,
    var.sql_admin_password
  )

  value_wo_version = 1
  content_type     = "SQL Server connection string"

  tags = local.tags
}
resource "azurerm_key_vault_secret" "incident_query_sql_connection" {
  name         = "incident-query-sql-connection-string"
  key_vault_id = azurerm_key_vault.main.id

  value_wo = format(
    "Server=tcp:%s,1433;Initial Catalog=%s;Persist Security Info=False;User ID=%s;Password=%s;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;",
    azurerm_mssql_server.main.fully_qualified_domain_name,
    azurerm_mssql_database.main.name,
    var.sql_admin_username,
    var.sql_admin_password
  )

  value_wo_version = 1
  content_type     = "SQL Server connection string"

  tags = local.tags
}

resource "azurerm_key_vault" "main" {
  name                          = "kv${local.compact_name}"
  location                      = azurerm_resource_group.main.location
  resource_group_name           = azurerm_resource_group.main.name
  tenant_id                     = data.azurerm_client_config.current.tenant_id
  sku_name                      = "standard"
  public_network_access_enabled = true
  rbac_authorization_enabled    = true
  soft_delete_retention_days    = 7
  purge_protection_enabled      = true

  network_acls {
    bypass         = "None"
    default_action = "Deny"
    ip_rules       = ["194.42.110.142/32"]
  }

  tags = local.tags
}

resource "azurerm_kubernetes_cluster" "main" {
  name                      = "aks-${local.base_name}"
  location                  = azurerm_resource_group.main.location
  resource_group_name       = azurerm_resource_group.main.name
  dns_prefix                = local.base_name
  sku_tier                  = "Free"
  oidc_issuer_enabled       = true
  workload_identity_enabled = true

  default_node_pool {
    name            = "system"
    node_count      = 1
    vm_size         = var.aks_node_vm_size
    os_disk_size_gb = 64
    type            = "VirtualMachineScaleSets"
    vnet_subnet_id  = azurerm_subnet.aks.id

    upgrade_settings {
      max_surge                     = "10%"
      drain_timeout_in_minutes      = 0
      node_soak_duration_in_minutes = 0
    }
  }

  # Keep a traditional fixed node pool; do not enable automatic node provisioning.
  node_provisioning_profile {
    mode = "Manual"
  }

  # AKS cluster identity. Application workloads use separate user-assigned identities.
  identity {
    type = "SystemAssigned"
  }

  role_based_access_control_enabled = true

  # Enable Microsoft Entra authentication and Azure RBAC for Kubernetes.
  azure_active_directory_role_based_access_control {
    tenant_id          = data.azurerm_client_config.current.tenant_id
    azure_rbac_enabled = true
  }

  network_profile {
    network_plugin      = "azure"
    network_plugin_mode = "overlay"
    load_balancer_sku   = "standard"
    outbound_type       = "loadBalancer"
  }

  tags = local.tags
}

# Separate workload identities for each application service.

resource "azurerm_user_assigned_identity" "event_ingestion" {
  name                = "id-${local.base_name}-ingestion"
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  tags                = local.tags
}

resource "azurerm_user_assigned_identity" "incident_worker" {
  name                = "id-${local.base_name}-worker"
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  tags                = local.tags
}

resource "azurerm_user_assigned_identity" "incident_query" {
  name                = "id-${local.base_name}-query"
  location            = azurerm_resource_group.main.location
  resource_group_name = azurerm_resource_group.main.name
  tags                = local.tags
}

# Federated credentials: each identity trusts only its own ServiceAccount.

resource "azurerm_federated_identity_credential" "event_ingestion" {
  name                = "fic-${local.base_name}-ingestion"
  resource_group_name = azurerm_resource_group.main.name
  parent_id           = azurerm_user_assigned_identity.event_ingestion.id

  issuer  = azurerm_kubernetes_cluster.main.oidc_issuer_url
  subject = "system:serviceaccount:incident-platform:event-ingestion-identity"

  audience = ["api://AzureADTokenExchange"]
}

resource "azurerm_federated_identity_credential" "incident_worker" {
  name                = "fic-${local.base_name}-worker"
  resource_group_name = azurerm_resource_group.main.name
  parent_id           = azurerm_user_assigned_identity.incident_worker.id

  issuer  = azurerm_kubernetes_cluster.main.oidc_issuer_url
  subject = "system:serviceaccount:incident-platform:incident-worker-identity"

  audience = ["api://AzureADTokenExchange"]
}

resource "azurerm_federated_identity_credential" "incident_query" {
  name                = "fic-${local.base_name}-query"
  resource_group_name = azurerm_resource_group.main.name
  parent_id           = azurerm_user_assigned_identity.incident_query.id

  issuer  = azurerm_kubernetes_cluster.main.oidc_issuer_url
  subject = "system:serviceaccount:incident-platform:incident-query-identity"

  audience = ["api://AzureADTokenExchange"]
}

# Event Ingestion can publish, but cannot consume.
resource "azurerm_role_assignment" "event_ingestion_servicebus" {
  scope                = azurerm_servicebus_topic.incident_created.id
  role_definition_name = "Azure Service Bus Data Sender"
  principal_id         = azurerm_user_assigned_identity.event_ingestion.principal_id
}

# Worker can consume, but cannot publish.
resource "azurerm_role_assignment" "incident_worker_servicebus" {
  scope                = azurerm_servicebus_namespace.main.id
  role_definition_name = "Azure Service Bus Data Owner"
  principal_id         = azurerm_user_assigned_identity.incident_worker.principal_id
}

# Worker can read only its own SQL connection-string secret.
resource "azurerm_role_assignment" "incident_worker_keyvault_secret" {
  scope = "${azurerm_key_vault.main.id}/secrets/incident-worker-sql-connection-string"

  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.incident_worker.principal_id

  depends_on = [
    azurerm_key_vault_secret.incident_worker_sql_connection
  ]
}

# Query API can read only its own SQL connection-string secret.
resource "azurerm_role_assignment" "incident_query_keyvault_secret" {
  scope = "${azurerm_key_vault.main.id}/secrets/incident-query-sql-connection-string"

  role_definition_name = "Key Vault Secrets User"
  principal_id         = azurerm_user_assigned_identity.incident_query.principal_id
  depends_on = [
    azurerm_key_vault_secret.incident_query_sql_connection
  ]
}

# Allow the AKS kubelet identity to pull container images from ACR.
resource "azurerm_role_assignment" "aks_acr_pull" {
  scope                = azurerm_container_registry.main.id
  role_definition_name = "AcrPull"
  principal_id         = azurerm_kubernetes_cluster.main.kubelet_identity[0].object_id
}
