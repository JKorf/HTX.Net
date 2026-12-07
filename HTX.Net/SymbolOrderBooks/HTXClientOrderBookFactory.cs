using HTX.Net.Interfaces.Clients;
using CryptoExchange.Net.OrderBook.V2;
using CryptoExchange.Net.OrderBook.V2.Interfaces;
using CryptoExchange.Net.SharedApis;
using Microsoft.Extensions.Logging;
using System;

namespace HTX.Net.SymbolOrderBooks
{
    /// <summary>
    /// Client order book factory
    /// </summary>
    public class HTXClientOrderBookFactory : ClientOrderBookFactory, IClientOrderBookFactory
    {
        /// <summary>
        /// ctor
        /// </summary>
        public HTXClientOrderBookFactory(ILoggerFactory logger, IHTXSharedApiClient api) : base(logger, api)
        {
        }

        /// <inheritdoc />
        public override IClientOrderBook Create(SharedSymbol symbol, int? levels = null, ExchangeParameters? exchangeParameters = null)
        {
            var config = new BookConfig(levels, levels)
            {
                SequencesAreConsecutive = symbol.TradingMode == TradingMode.Spot
            };
            return Create(symbol, config, exchangeParameters);
        }

        /// <inheritdoc />
        protected override ResolvedApis ResolveApis(TradingMode mode)
        {
            var apis = base.ResolveApis(mode);
            apis.SnapshotRequestApi = _api.GetCapability<IGetOrderBookSocket>(mode)?.Capability ?? apis.SnapshotRequestApi;
            DetermineDepthSupport(apis);
            return apis;
        }
    }
}
