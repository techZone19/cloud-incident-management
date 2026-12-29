
output "resource_group_name" {
  value = azurerm_resource_group.main.name
}

output "acr_name" {
  value = azurerm_container_registry.main.name
}

output "acr_login_server" {
  value = azurerm_container_registry.main.login_server
}

output "aks_cluster_name" {
  value = azurerm_kubernetes_cluster.main.name
}

output "sql_server_fqdn" {
  value = azurerm_mssql_server.main.fully_qualified_domain_name
}

output "sql_database_name" {
  value = azurerm_mssql_database.main.name
}

output "service_bus_namespace_fqdn" {
  value = "${azurerm_servicebus_namespace.main.name}.servicebus.windows.net"
}

output "service_bus_topic_name" {
  value = azurerm_servicebus_topic.incident_created.name
}

output "service_bus_subscription_name" {
  value = azurerm_servicebus_subscription.incident_processing.name
}

output "key_vault_name" {
  value = azurerm_key_vault.main.name
}

output "log_analytics_workspace_id" {
  value = azurerm_log_analytics_workspace.main.id
}

output "application_insights_id" {
  value = azurerm_application_insights.main.id
}

output "event_ingestion_identity_client_id" {
  description = "Client ID for Event Ingestion API Workload Identity."
  value       = azurerm_user_assigned_identity.event_ingestion.client_id
}

output "incident_worker_identity_client_id" {
  description = "Client ID for Incident Processing Worker Workload Identity."
  value       = azurerm_user_assigned_identity.incident_worker.client_id
}

output "incident_query_identity_client_id" {
  description = "Client ID for Incident Query API Workload Identity."
  value       = azurerm_user_assigned_identity.incident_query.client_id
}

output "event_ingestion_identity_principal_id" {
  value = azurerm_user_assigned_identity.event_ingestion.principal_id
}

output "incident_worker_identity_principal_id" {
  value = azurerm_user_assigned_identity.incident_worker.principal_id
}

output "incident_query_identity_principal_id" {
  value = azurerm_user_assigned_identity.incident_query.principal_id
}

output "aks_oidc_issuer_url" {
  description = "OIDC issuer URL used for Workload Identity federation."
  value       = azurerm_kubernetes_cluster.main.oidc_issuer_url
}


output "vnet_id" {
  value = azurerm_virtual_network.main.id
}

output "aks_subnet_id" {
  value = azurerm_subnet.aks.id
}

output "redis_hostname" {
  value = azurerm_managed_redis.main.hostname
}

output "redis_port" {
  value = azurerm_managed_redis.main.default_database[0].port
}

output "redis_private_endpoint_id" {
  value = azurerm_private_endpoint.redis.id
}

output "redis_private_endpoint_ip" {
  value = azurerm_private_endpoint.redis.private_service_connection[0].private_ip_address
}

output "github_actions_identity_client_id" {
  description = "Client ID used by GitHub Actions OIDC login."
  value       = azurerm_user_assigned_identity.github_actions.client_id
}

output "azure_tenant_id" {
  value = data.azurerm_client_config.current.tenant_id
}

output "azure_subscription_id" {
  value = data.azurerm_client_config.current.subscription_id
}

output "key_vault_uri" {
  description = "Key Vault URI used by application workloads."
  value       = azurerm_key_vault.main.vault_uri
}
