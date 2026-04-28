using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using System;

namespace CTKValidateReceivedQty
{
    public class ValidateReceivedQuantity : IPlugin
    {
        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var factory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var service = factory.CreateOrganizationService(context.UserId);

            if (!context.InputParameters.Contains("Target")) return;

            var target = (Entity)context.InputParameters["Target"];
            if (target.LogicalName != "ctkyelo_materialrequestlinereceiving") return;

            // ===== PreImage (MANDATORY for Update) =====
            Entity preImage = null;
            if (context.PreEntityImages.Contains("PreImage"))
                preImage = context.PreEntityImages["PreImage"];

            // ===== Helper: Read value from Target OR PreImage =====
            T GetValue<T>(string attributeName)
            {
                if (target.Attributes.Contains(attributeName))
                    return target.GetAttributeValue<T>(attributeName);

                if (preImage != null && preImage.Attributes.Contains(attributeName))
                    return preImage.GetAttributeValue<T>(attributeName);

                return default;
            }

            // ===== Validate Status Reason =====
            var statusReason = GetValue<OptionSetValue>("ctkyelo_linestatusreason")?.Value;
            const int RECEIVED_STATUS = 573850006; // your "Received" value

            if (statusReason != RECEIVED_STATUS)
                return;

            // ===== Get Received Quantity (DECIMAL) =====
            decimal receivedQty = GetValue<decimal?>("ctkyelo_receivedquantity") ?? 0;

            if (receivedQty <= 0)
                return;

            // ===== Get Product & Warehouse =====
            var product = GetValue<EntityReference>("ctkyelo_product");
            var warehouse = GetValue<EntityReference>("ctkyelo_fromwarehouse");

            if (product == null || warehouse == null)
                throw new InvalidPluginExecutionException(
                    "Product and From Warehouse must be filled before receiving."
                );

            // ===== Query Product Inventory =====
            var qe = new QueryExpression("msdyn_productinventory")
            {
                ColumnSet = new ColumnSet("msdyn_qtyavailable")
            };

            qe.Criteria.AddCondition("msdyn_product", ConditionOperator.Equal, product.Id);
            qe.Criteria.AddCondition("msdyn_warehouse", ConditionOperator.Equal, warehouse.Id);

            var inventoryResult = service.RetrieveMultiple(qe);

            if (inventoryResult.Entities.Count == 0)
                throw new InvalidPluginExecutionException(
                    "No inventory record found for the selected product and warehouse."
                );

            // ===== Available Qty is DOUBLE in Dataverse =====
            double availableQtyDouble =
                inventoryResult.Entities[0].GetAttributeValue<double?>("msdyn_qtyavailable") ?? 0;

            decimal availableQty = Convert.ToDecimal(availableQtyDouble);

            // ===== FINAL VALIDATION =====
            if (receivedQty > availableQty)
            {
                throw new InvalidPluginExecutionException(
                    $"Received Quantity ({receivedQty}) cannot be greater than Available Quantity ({availableQty})."
                );
            }
        }
    }
}
