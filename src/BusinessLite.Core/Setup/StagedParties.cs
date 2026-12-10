using BusinessLite.Core.Parties;

namespace BusinessLite.Core.Setup;

public sealed partial class OwnerPreviewSession
{
    public IReadOnlyList<PartyContact> SearchStagedParties(long businessId, long locationId,
        string search = "", bool includeInactive = false, int limit = 100, int offset = 0)
        => ExecuteCatalogueTransaction(businessId, locationId, null, false,
            (db, tx, scope) => PartyRepository.Search(db, tx, scope, search, includeInactive, limit, offset));

    internal IReadOnlyList<PartyContact> SearchCheckoutCustomers(long businessId, long locationId, string search)
        => ExecuteCatalogueTransaction(businessId, locationId, null, false,
            (db, tx, scope) => PartyRepository.Search(db, tx, scope, search, false, 51, customersOnly: true));

    public long SetStagedCreditLimit(long businessId, long locationId, long expectedSettingsRevision,
        long partyId, long expectedPartyRevision, long limitPaise, string reason)
        => ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true,
            (db, tx, scope) => CustomerCreditPolicy.SetLimit(db, tx, scope, partyId, expectedPartyRevision, limitPaise, reason), allowOperationalWrite: true);

    public long CreateStagedParty(long businessId, long locationId, long expectedSettingsRevision, PartyDraft input)
        => ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true,
            (db, tx, scope) => PartyRepository.Save(db, tx, scope, null, null, input), allowOperationalWrite: true);

    public long UpdateStagedParty(long businessId, long locationId, long expectedSettingsRevision,
        long partyId, long expectedPartyRevision, PartyDraft input)
        => ExecuteCatalogueTransaction(businessId, locationId, expectedSettingsRevision, true,
            (db, tx, scope) => PartyRepository.Save(db, tx, scope, partyId, expectedPartyRevision, input), allowOperationalWrite: true);
}
